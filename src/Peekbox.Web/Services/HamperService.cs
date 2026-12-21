using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Peekbox.Web.Data;
using Peekbox.Web.Security;

namespace Peekbox.Web.Services;

// Finds and saves a visitor's unfinished hamper. The browser holds only a random token in a cookie.
public sealed class HamperService(PeekboxDbContext db, TimeProvider clock, BuilderLimits limits)
{
    // null when there is no cookie, the cookie names no row (an old or made-up token), or the hamper is already an
    // order: an ordered hamper is finished, so the cart is empty and the next save starts a new hamper (F48).
    public async Task<Hamper?> FindAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (!SecretToken.IsWellFormed(token))
        {
            return null;
        }

        return await db.Hampers.FirstOrDefaultAsync(h => h.Token == token && h.OrderId == null, cancellationToken);
    }

    // Updates the visitor's row, or creates it at the first save. A token from the browser is only used to look a row up:
    // an unknown one never becomes the token of a new row.
    public async Task<Hamper> SaveAsync(string? token, long budgetVnd, DateOnly? deliveryDate, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow();
        var hamper = await FindAsync(token, cancellationToken);
        if (hamper is null)
        {
            hamper = new Hamper { Token = SecretToken.New(), CreatedAt = now };
            db.Hampers.Add(hamper);
        }

        hamper.BudgetVnd = budgetVnd;
        hamper.DeliveryDate = deliveryDate;
        hamper.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        return hamper;
    }

    // The packaging choices, in page order (F33).
    public Task<List<PackagingOption>> PackagingOptionsAsync(CancellationToken cancellationToken = default) =>
        db.Packagings.AsNoTracking()
            .OrderBy(p => p.SortOrder)
            .Select(p => new PackagingOption(p.Id, p.Name, p.Description, p.FeeVnd, p.ImagePath))
            .ToListAsync(cancellationToken);

    // What is in the hamper, in catalogue order, with the money worked out by Pricing. The packaging counts once the box
    // holds an item: the one the visitor picked, or the first choice until they pick (mockups 26 and 27: "chưa chọn"
    // while the box is empty, "Hộp giấy kraft 0đ" once it is not). The budget covers the packaging too (decision
    // 2026-12-20), so even an empty box keeps room for the one its first item will bring (Box.CountedPackagingVnd).
    public async Task<Box> BoxAsync(Hamper hamper, CancellationToken cancellationToken = default)
    {
        var rows = await db.HamperItems.AsNoTracking()
            .Where(l => l.HamperId == hamper.Id)
            .OrderBy(l => l.ProductId)
            .Select(l => new
            {
                l.Quantity, l.Product!.Slug, l.Product.Name, l.Product.Brand, l.Product.Origin, l.Product.ImagePath,
                l.Product.WeightGrams, l.Product.ExpiryDate, l.Product.PriceVnd, l.Product.Stock,
            })
            .ToListAsync(cancellationToken);

        var items = rows.ToDictionary(r => r.Slug, r => new PricedItem(r.Slug, r.PriceVnd, r.ExpiryDate, r.Stock));
        var lines = rows.Select(r => new HamperLine(r.Slug, r.Quantity)).ToList();
        var options = await PackagingOptionsAsync(cancellationToken);
        var chosen = options.FirstOrDefault(p => p.Id == hamper.PackagingId) ?? options.FirstOrDefault();
        var counted = chosen?.FeeVnd ?? 0;
        var boxLines = rows.Select(r => new BoxLine(
            r.Slug, r.Name, r.Brand, r.Origin, r.ImagePath, r.WeightGrams, r.ExpiryDate, r.PriceVnd, r.Quantity, Pricing.LineVnd(items[r.Slug], r.Quantity),
            InDate: hamper.DeliveryDate is not { } date || BuilderLimits.IsInDate(r.ExpiryDate, date),
            NextStatus: Pricing.StatusOf(items[r.Slug], hamper.BudgetVnd, hamper.DeliveryDate, lines, items, counted))).ToList();

        var packaging = rows.Count > 0 ? chosen : null;
        var quote = Pricing.Quote(hamper.BudgetVnd, lines, items, packaging?.FeeVnd ?? 0);
        var startedFrom = hamper.StartedFromId is { } from && rows.Count > 0
            ? await db.ReadyHampers.Where(h => h.Id == from).Select(h => h.Name).SingleOrDefaultAsync(cancellationToken)
            : null;
        return new Box(hamper.BudgetVnd, hamper.DeliveryDate, boxLines, quote, lines, items, packaging)
        {
            StartedFrom = startedFrom,
            CountedPackagingVnd = counted,
            PackagingOptions = options,
            Coupon = rows.Count > 0 ? await AppliedCouponAsync(hamper.CouponCode, quote.GoodsVnd, cancellationToken) : null,
        };
    }

    // The code on the hamper as it stands today (F38): what it takes off, or why it no longer works. Read again with every
    // box, so an expired code or a box that fell under the minimum is noticed at once.
    private async Task<AppliedCoupon?> AppliedCouponAsync(string? code, long goodsVnd, CancellationToken cancellationToken)
    {
        if (code is null)
        {
            return null;
        }

        var coupon = await db.Coupons.AsNoTracking().FirstOrDefaultAsync(c => c.Code == code, cancellationToken);
        var problem = CouponRules.Check(coupon, goodsVnd, limits.Today);
        return problem == CouponProblem.None
            ? new AppliedCoupon(coupon!.Id, coupon.Code, CouponRules.Label(coupon), CouponRules.Discount(coupon, goodsVnd), problem, null)
            : new AppliedCoupon(coupon?.Id ?? 0, code, coupon is null ? "" : CouponRules.Label(coupon), 0, problem, CouponRules.Message(problem, coupon));
    }

    // "Áp dụng" in the cart (F38). The code is kept on the hamper only when it works for this box today; otherwise nothing
    // changes and the problem comes back for the page to say.
    public async Task<CouponProblem> ApplyCouponAsync(Hamper hamper, Box box, string? text, CancellationToken cancellationToken = default)
    {
        var code = CouponRules.Normalize(text);
        if (code.Length == 0)
        {
            return CouponProblem.Empty;
        }

        var coupon = code.Length > Coupon.CodeMaxLength ? null : await db.Coupons.AsNoTracking().FirstOrDefaultAsync(c => c.Code == code, cancellationToken);
        var problem = CouponRules.Check(coupon, box.Quote.GoodsVnd, limits.Today);
        if (problem == CouponProblem.None)
        {
            hamper.CouponCode = coupon!.Code;
            hamper.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }

        return problem;
    }

    // The message for a code that was refused, with the numbers it quotes (its minimum, its first day).
    public async Task<string> CouponMessageAsync(CouponProblem problem, string? text, CancellationToken cancellationToken = default)
    {
        var code = CouponRules.Normalize(text);
        var coupon = code.Length is > 0 and <= Coupon.CodeMaxLength ? await db.Coupons.AsNoTracking().FirstOrDefaultAsync(c => c.Code == code, cancellationToken) : null;
        return CouponRules.Message(problem, coupon);
    }

    // "Bỏ mã" in the cart.
    public async Task RemoveCouponAsync(Hamper hamper, CancellationToken cancellationToken = default)
    {
        hamper.CouponCode = null;
        hamper.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
    }

    // Saves the visitor's packaging (F33). Nothing is saved for an id that is not a packaging, nor for one whose fee does
    // not fit in the budget (Box.PackagingFits: the page shows that choice turned off, so only an old page or a hand-made
    // request meets this). The box is read again under the hamper's lock (LockAsync), not taken from the request: an item added
    // at the same moment would otherwise not be counted.
    public async Task<PackagingChange> SetPackagingAsync(Hamper hamper, string packagingId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await LockAsync(hamper, cancellationToken);
        var box = await BoxAsync(hamper, cancellationToken);
        var option = box.PackagingOptions.FirstOrDefault(p => p.Id == packagingId);
        if (option is null)
        {
            return PackagingChange.UnknownPackaging;
        }

        if (!box.PackagingFits(option))
        {
            return PackagingChange.OverBudget;
        }

        hamper.PackagingId = packagingId;
        hamper.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return PackagingChange.Done;
    }

    // The two changes that check the budget (an item added, a packaging chosen) run one at a time for one hamper: the second
    // waits here and then checks the box the first left. Without it two requests at the same moment (two tabs, a double tap)
    // both read the box before either wrote, and both passed a cap that only one fits under (19 of 20 pairs on the published
    // build). The lock is a PostgreSQL advisory lock held until the transaction ends, as OrderService holds one per delivery
    // day. The hamper is read again, since its budget or packaging may have changed after this request first read it.
    private async Task<IDbContextTransaction> LockAsync(Hamper hamper, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({HamperLockKey(hamper.Id)})", cancellationToken);
        await db.Entry(hamper).ReloadAsync(cancellationToken);
        return transaction;
    }

    // One number per hamper for pg_advisory_xact_lock; its prefix keeps it clear of the other locks (delivery days, first owner).
    private static long HamperLockKey(int hamperId) => 0x50_45_48_4D_00_00_00_00L + hamperId;

    // How many hampers the header's cart link counts (F37): the visitor's hamper is in the cart once it holds an item
    // (decision 2026-11-16), so this is 1 or 0; an ordered hamper is no longer in the cart. One small query, run on every page.
    public async Task<int> CartCountAsync(string? token, CancellationToken cancellationToken = default) =>
        !SecretToken.IsWellFormed(token)
            ? 0
            : await db.HamperItems.AnyAsync(l => l.Hamper!.Token == token && l.Hamper.OrderId == null, cancellationToken) ? 1 : 0;

    // "Xóa hộp" in the cart (F37): the items and the packaging choice go; the budget and the date stay, so the builder
    // opens again at step 2.
    public async Task ClearAsync(Hamper hamper, CancellationToken cancellationToken = default)
    {
        await db.HamperItems.Where(l => l.HamperId == hamper.Id).ExecuteDeleteAsync(cancellationToken);
        hamper.PackagingId = null;
        hamper.StartedFromId = null;
        hamper.CouponCode = null;
        hamper.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
    }

    // "Chọn hộp này" (F15): the ready hamper's items and packaging replace what is in the visitor's box. The budget follows
    // ReadyHamperCard.BudgetAfterUse; the delivery date is kept. A visitor with no hamper yet gets one with no date. The rules of SetQuantityAsync are not run here: the caller has checked
    // the stock (ReadyHamperCard.SoldOut), and an item that expires too early for the date is shown and blocked by the
    // builder and the review page, as after a date change (decision 2026-11-17).
    public async Task<Hamper> UseReadyHamperAsync(Hamper? hamper, ReadyHamperCard card, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow();
        if (hamper is null)
        {
            hamper = new Hamper { Token = SecretToken.New(), CreatedAt = now };
            db.Hampers.Add(hamper);
        }
        else
        {
            await db.HamperItems.Where(l => l.HamperId == hamper.Id).ExecuteDeleteAsync(cancellationToken);
        }

        var slugs = card.Lines.Select(l => l.Slug).ToList();
        var ids = await db.Products.Where(p => slugs.Contains(p.Slug)).ToDictionaryAsync(p => p.Slug, p => p.Id, cancellationToken);
        hamper.Items = card.Lines.Select(l => new HamperItem { ProductId = ids[l.Slug], Quantity = l.Quantity }).ToList();
        hamper.PackagingId = card.Packaging.Id;
        hamper.StartedFromId = await db.ReadyHampers.Where(h => h.Slug == card.Slug).Select(h => (int?)h.Id).SingleAsync(cancellationToken);
        hamper.BudgetVnd = card.BudgetAfterUse(hamper.BudgetVnd);
        hamper.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        return hamper;
    }

    // "Đặt lại hộp này" (wave 5): the items of an earlier order, how many of each, as they are on sale now. An item that cannot be had in
    // that amount (short of stock) stops the whole thing: a hamper is not changed behind the visitor's back by leaving something out.
    // The expiry rule waits for a delivery date, as after "Chọn hộp này".
    public async Task<IReadOnlyList<OrderAgainShort>> ShortOfAsync(Order order, CancellationToken cancellationToken = default)
    {
        var ids = order.Items.Select(i => i.ProductId).ToList();
        var stock = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Stock, cancellationToken);
        return order.Items
            .Where(i => !stock.TryGetValue(i.ProductId, out var have) || have < i.Quantity)
            .Select(i => new OrderAgainShort(i.Name, i.Quantity, stock.GetValueOrDefault(i.ProductId)))
            .ToList();
    }

    // Puts the order's items and packaging in the visitor's box, replacing what was there; the caller has checked ShortOfAsync. The budget is
    // raised to what the items and the packaging cost now when it is lower (the budget covers both, decision 2026-12-20); a higher one and
    // the delivery date are kept (as UseReadyHamperAsync does).
    public async Task<Hamper> UseOrderAsync(Hamper? hamper, Order order, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow();
        if (hamper is null)
        {
            hamper = new Hamper { Token = SecretToken.New(), CreatedAt = now };
            db.Hampers.Add(hamper);
        }
        else
        {
            await db.HamperItems.Where(l => l.HamperId == hamper.Id).ExecuteDeleteAsync(cancellationToken);
        }

        var ids = order.Items.Select(i => i.ProductId).ToList();
        var prices = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.PriceVnd, cancellationToken);
        hamper.Items = order.Items.Select(i => new HamperItem { ProductId = i.ProductId, Quantity = i.Quantity }).ToList();
        // The order keeps the packaging's name, not its id; a name that is gone leaves the choice open (the box then uses the first one).
        var options = await PackagingOptionsAsync(cancellationToken);
        var packaging = options.FirstOrDefault(p => p.Name == order.PackagingName);
        hamper.PackagingId = packaging?.Id;
        hamper.StartedFromId = null;
        var goods = order.Items.Sum(i => Pricing.LineVnd(prices.GetValueOrDefault(i.ProductId), i.Quantity));
        hamper.BudgetVnd = Math.Max(hamper.BudgetVnd, goods + ((packaging ?? options.FirstOrDefault())?.FeeVnd ?? 0));
        hamper.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        return hamper;
    }

    // "Bỏ món hết hạn": each late line goes the same way "−" at one does, so what the last one out clears stays in one place.
    public async Task RemoveLateAsync(Hamper hamper, Box box, CancellationToken cancellationToken = default)
    {
        foreach (var line in box.OutOfDate)
        {
            await SetQuantityAsync(hamper, line.Slug, 0, cancellationToken);
        }
    }

    // Sets how many of an item are in the hamper (F20). 0 or less takes it out. Going up is allowed only when the last
    // one added still passes every rule of Pricing.StatusOf (stock, the delivery date, the budget); going down always is,
    // so a visitor who lowered the budget can still take things out.
    public async Task<QuantityChange> SetQuantityAsync(Hamper hamper, string slug, int quantity, CancellationToken cancellationToken = default)
    {
        try
        {
            return await ChangeQuantityLockedAsync(hamper, slug, quantity, cancellationToken);
        }
        catch (Exception e) when (e is DbUpdateConcurrencyException || e is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } })
        {
            // The hamper's lock keeps two changes of one box apart, so this is for a writer that does not take it ("Xóa hộp", the
            // nightly clean-up) changing the same line at the same moment. Look again from the database and apply this request
            // once more; it then updates the line or finds nothing left to do.
            db.ChangeTracker.Clear();
            var fresh = await db.Hampers.FirstAsync(h => h.Id == hamper.Id, cancellationToken);
            return await ChangeQuantityLockedAsync(fresh, slug, quantity, cancellationToken);
        }
    }

    private async Task<QuantityChange> ChangeQuantityLockedAsync(Hamper hamper, string slug, int quantity, CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(hamper, cancellationToken);
        var change = await ChangeQuantityAsync(hamper, slug, quantity, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return change;
    }

    private async Task<QuantityChange> ChangeQuantityAsync(Hamper hamper, string slug, int quantity, CancellationToken cancellationToken)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.Slug == slug, cancellationToken);
        if (product is null)
        {
            return QuantityChange.UnknownItem;
        }

        var line = await db.HamperItems.FirstOrDefaultAsync(l => l.HamperId == hamper.Id && l.ProductId == product.Id, cancellationToken);
        var current = line?.Quantity ?? 0;
        if (quantity == current || (quantity <= 0 && line is null))
        {
            return QuantityChange.Done;
        }

        if (quantity > current)
        {
            // The hamper as it would be one short of the new amount: then "one more" is exactly the last one added.
            var box = await BoxAsync(hamper, cancellationToken);
            var item = new PricedItem(product.Slug, product.PriceVnd, product.ExpiryDate, product.Stock);
            var items = new Dictionary<string, PricedItem>(box.Items) { [slug] = item };
            var lines = box.HamperLines.Where(l => l.Slug != slug).Append(new HamperLine(slug, quantity - 1)).ToList();
            if (Pricing.StatusOf(item, hamper.BudgetVnd, hamper.DeliveryDate, lines, items, box.CountedPackagingVnd) != ItemStatus.Ok)
            {
                return QuantityChange.NotAllowed;
            }
        }

        if (quantity <= 0)
        {
            db.HamperItems.Remove(line!);
            // The last item out: the box no longer comes from a ready hamper, and its packaging choice goes, as with "Xóa hộp":
            // the step is locked again, and a dear packaging nobody can see would otherwise keep part of the budget.
            if (!await db.HamperItems.AnyAsync(l => l.HamperId == hamper.Id && l.ProductId != product.Id, cancellationToken))
            {
                hamper.StartedFromId = null;
                hamper.PackagingId = null;
            }
        }
        else if (line is null)
        {
            db.HamperItems.Add(new HamperItem { HamperId = hamper.Id, ProductId = product.Id, Quantity = quantity });
        }
        else
        {
            line.Quantity = quantity;
        }

        hamper.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return QuantityChange.Done;
    }
}

public enum QuantityChange { Done, UnknownItem, NotAllowed }

public enum PackagingChange { Done, UnknownPackaging, OverBudget }

// One line of "Hộp của bạn" and of the review page. InDate is false when the delivery date changed after the item went
// in (the review page blocks it, F35); NextStatus says whether one more fits (it turns the + button off).
public sealed record BoxLine(
    string Slug, string Name, string Brand, string Origin, string ImagePath, int WeightGrams, DateOnly? ExpiryDate,
    long PriceVnd, int Quantity, long LineVnd, bool InDate, ItemStatus NextStatus);

// One packaging choice (F33).
public sealed record PackagingOption(string Id, string Name, string Description, long FeeVnd, string ImagePath);

// The code on the hamper (F38) as it stands today: what it takes off (DiscountVnd, 0 when it does not work), or Problem and
// Note (the sentence for the page) when it no longer works.
public sealed record AppliedCoupon(int Id, string Code, string Label, long DiscountVnd, CouponProblem Problem, string? Note)
{
    public bool Works => Problem == CouponProblem.None;
}

// The hamper's items, its packaging and its quote. The view shows these numbers and never adds anything up itself.
// Packaging is null while the box is empty (the step is locked then).
public sealed record Box(
    long BudgetVnd, DateOnly? DeliveryDate, IReadOnlyList<BoxLine> Lines, Quote Quote,
    IReadOnlyList<HamperLine> HamperLines, IReadOnlyDictionary<string, PricedItem> Items, PackagingOption? Packaging)
{
    // The name of the ready hamper the box was filled from, while it holds items ("Bạn đang sửa Hộp Sum Vầy").
    public string? StartedFrom { get; init; }

    // The packaging fee the budget keeps room for: the box's packaging, or, while the box is empty, the one its first item
    // brings (decision 2026-12-20). Quote.PackagingVnd is 0 while the box is empty, this is not.
    public long CountedPackagingVnd { get; init; }

    // Every packaging choice, in page order (F33).
    public IReadOnlyList<PackagingOption> PackagingOptions { get; init; } = [];

    // The discount code on the hamper, or null (F38).
    public AppliedCoupon? Coupon { get; init; }

    // What the code takes off the goods (0 when there is none or it does not work).
    public long DiscountVnd => Coupon?.DiscountVnd ?? 0;

    // Goods and packaging with the discount taken off; the delivery fee comes on top at checkout. Quote.TotalVnd stays the
    // price before any code, as the builder and the shared pricing vectors have it.
    public long PayVnd => Quote.TotalVnd - DiscountVnd;

    public int Count => Lines.Sum(l => l.Quantity);

    // Lines whose item expires too early for the delivery date (F35): the review page blocks the order until they go.
    public IReadOnlyList<BoxLine> OutOfDate => Lines.Where(l => !l.InDate).ToList();

    // What is left of the budget, or how far over it the box is (Quote.OverBudget says which).
    public long LeftOrOverVnd => Math.Abs(Quote.RemainingVnd);

    public int QuantityOf(string slug) => Lines.FirstOrDefault(l => l.Slug == slug)?.Quantity ?? 0;

    // Whether one more of an item (in the hamper or not) can go in.
    public ItemStatus StatusOf(PricedItem item) => Pricing.StatusOf(item, BudgetVnd, DeliveryDate, HamperLines, Items, CountedPackagingVnd);

    // What is left for items: the budget less the goods and the packaging. The same as Quote.RemainingVnd once the box
    // holds an item; while it is empty, the packaging its first item brings is kept aside already.
    public long LeftForItemsVnd => BudgetVnd - Quote.GoodsVnd - CountedPackagingVnd;

    // How far one more of an item would pass the budget: the "Vượt X" button, on a card and on the item page.
    public long OverByVnd(long priceVnd) => priceVnd - LeftForItemsVnd;

    // Whether a packaging can be chosen for this box, and how far past the budget it would take it (Pricing.PackagingFits).
    public bool PackagingFits(PackagingOption option) => Pricing.PackagingFits(BudgetVnd, Quote.GoodsVnd, option.FeeVnd, CountedPackagingVnd);

    public long PackagingOverVnd(PackagingOption option) => Pricing.PackagingOverVnd(BudgetVnd, Quote.GoodsVnd, option.FeeVnd);
}

// An item of an earlier order that cannot be had now: its name, how many the order had, how many are in stock.
public sealed record OrderAgainShort(string Name, int Wanted, int Stock);
