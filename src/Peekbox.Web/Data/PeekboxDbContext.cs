using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Peekbox.Web.Security.Admin;

namespace Peekbox.Web.Data;

// IDataProtectionKeyContext: the keys that sign the anti-forgery tokens and the TempData cookie are kept in this database
// (see Program.cs), so a new container after a deploy still reads what the old one signed.
public class PeekboxDbContext(DbContextOptions<PeekboxDbContext> options)
    : IdentityDbContext<AdminUser, IdentityRole<int>, int>(options), IDataProtectionKeyContext
{
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<Hamper> Hampers => Set<Hamper>();

    public DbSet<HamperItem> HamperItems => Set<HamperItem>();

    public DbSet<Packaging> Packagings => Set<Packaging>();

    public DbSet<Ward> Wards => Set<Ward>();

    public DbSet<Coupon> Coupons => Set<Coupon>();

    public DbSet<ShopSettings> ShopSettings => Set<ShopSettings>();

    public DbSet<AdminAuditEntry> AdminAudit => Set<AdminAuditEntry>();

    public DbSet<AdminRecoveryCode> AdminRecoveryCodes => Set<AdminRecoveryCode>();

    public DbSet<DailyCounter> DailyCounters => Set<DailyCounter>();

    public DbSet<Review> Reviews => Set<Review>();

    public DbSet<Campaign> Campaigns => Set<Campaign>();

    public DbSet<DeliveryRule> DeliveryRules => Set<DeliveryRule>();

    public DbSet<DeliveryDay> DeliveryDays => Set<DeliveryDay>();

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<OrderItem> OrderItems => Set<OrderItem>();

    public DbSet<Occasion> Occasions => Set<Occasion>();

    public DbSet<ReadyHamper> ReadyHampers => Set<ReadyHamper>();

    public DbSet<ReadyHamperItem> ReadyHamperItems => Set<ReadyHamperItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // The framework's tables first (users, roles, the link between them, claims, logins, tokens), then ours.
        base.OnModelCreating(modelBuilder);
        ConfigureAdminTables(modelBuilder);

        // Accent-free search on the builder ("mut" finds "Mứt", "dak lak" finds "Đắk Lắk"). The extension comes with
        // PostgreSQL (on Fedora in the postgresql-contrib package) and a database owner may switch it on.
        modelBuilder.HasPostgresExtension("unaccent");

        modelBuilder.Entity<Category>(category =>
        {
            category.Property(c => c.Id).HasMaxLength(40);
            category.Property(c => c.Name).HasMaxLength(100);
        });

        modelBuilder.Entity<Product>(product =>
        {
            product.HasIndex(p => p.Slug).IsUnique();
            product.Property(p => p.Slug).HasMaxLength(100);
            product.Property(p => p.CategoryId).HasMaxLength(40);
            product.Property(p => p.Name).HasMaxLength(200);
            product.Property(p => p.Brand).HasMaxLength(100);
            product.Property(p => p.Origin).HasMaxLength(100);
            product.Property(p => p.Description).HasMaxLength(1000);
            product.Property(p => p.ImagePath).HasMaxLength(300);
            // A category with items cannot be deleted by accident.
            product.HasOne(p => p.Category).WithMany(c => c.Products).HasForeignKey(p => p.CategoryId).OnDelete(DeleteBehavior.Restrict);
            product.ToTable(table =>
            {
                table.HasCheckConstraint("CK_Products_PriceVnd", "\"PriceVnd\" > 0");
                table.HasCheckConstraint("CK_Products_Stock", "\"Stock\" >= 0");
            });
        });

        modelBuilder.Entity<Hamper>(hamper =>
        {
            hamper.HasIndex(h => h.Token).IsUnique();
            hamper.Property(h => h.Token).HasMaxLength(64);
            hamper.Property(h => h.PackagingId).HasMaxLength(40);
            hamper.Property(h => h.CouponCode).HasMaxLength(Coupon.CodeMaxLength);
            // A packaging that some hamper uses cannot be deleted by accident.
            hamper.HasOne(h => h.Packaging).WithMany().HasForeignKey(h => h.PackagingId).OnDelete(DeleteBehavior.Restrict);
            hamper.ToTable(table => table.HasCheckConstraint("CK_Hampers_BudgetVnd", "\"BudgetVnd\" >= 0"));
            // One hamper makes at most one order; an order is never deleted while a hamper points at it.
            hamper.HasIndex(h => h.OrderId).IsUnique();
            hamper.HasOne(h => h.Order).WithOne().HasForeignKey<Hamper>(h => h.OrderId).OnDelete(DeleteBehavior.Restrict);
            // Deleting a ready hamper only forgets where a visitor's box came from.
            hamper.HasOne(h => h.StartedFrom).WithMany().HasForeignKey(h => h.StartedFromId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Packaging>(packaging =>
        {
            packaging.Property(p => p.Id).HasMaxLength(40);
            packaging.Property(p => p.Name).HasMaxLength(100);
            packaging.Property(p => p.Description).HasMaxLength(300);
            packaging.Property(p => p.ImagePath).HasMaxLength(300);
            packaging.ToTable(table => table.HasCheckConstraint("CK_Packagings_FeeVnd", "\"FeeVnd\" >= 0"));
        });

        modelBuilder.Entity<Coupon>(coupon =>
        {
            coupon.HasIndex(c => c.Code).IsUnique();
            coupon.Property(c => c.Code).HasMaxLength(Coupon.CodeMaxLength);
            coupon.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
            coupon.ToTable(table => table.HasCheckConstraint("CK_Coupons_Value",
                "\"Value\" > 0 AND (\"Kind\" <> 'Percent' OR \"Value\" <= 100) AND \"MinGoodsVnd\" >= 0 AND \"Uses\" >= 0"));
        });

        modelBuilder.Entity<ShopSettings>(settings =>
        {
            settings.Property(s => s.Id).ValueGeneratedNever();
            settings.Property(s => s.Phone).HasMaxLength(30);
            settings.Property(s => s.Email).HasMaxLength(120);
            settings.Property(s => s.Address).HasMaxLength(200);
            settings.Property(s => s.SupportHours).HasMaxLength(60);
            settings.Property(s => s.ZaloUrl).HasMaxLength(200);
            settings.Property(s => s.BannerOccasion).HasMaxLength(40);
            // One row only, and a window must take at least one order.
            settings.ToTable(table => table.HasCheckConstraint("CK_ShopSettings_Row", "\"Id\" = 1 AND \"OrdersPerWindow\" > 0"));
        });

        modelBuilder.Entity<AdminRecoveryCode>(code =>
        {
            code.ToTable("AdminRecoveryCodes");
            code.Property(c => c.CodeHash).HasMaxLength(64);
            code.HasIndex(c => new { c.UserId, c.CodeHash }).IsUnique();
            code.HasOne<AdminUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DailyCounter>(counter =>
        {
            counter.HasKey(c => new { c.Day, c.Name });
            counter.Property(c => c.Name).HasMaxLength(DailyCounter.NameMaxLength);
            counter.ToTable(table => table.HasCheckConstraint("CK_DailyCounters_Count", "\"Count\" >= 0"));
        });

        modelBuilder.Entity<Review>(review =>
        {
            review.Property(r => r.AuthorName).HasMaxLength(Review.NameMaxLength);
            review.Property(r => r.Text).HasMaxLength(Review.TextMaxLength);
            review.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            // One review per item per order: the database says no to a second, however many are sent at once.
            review.HasIndex(r => new { r.OrderId, r.ProductId }).IsUnique();
            review.HasIndex(r => new { r.Status, r.CreatedAt });
            review.HasOne(r => r.Product).WithMany().HasForeignKey(r => r.ProductId).OnDelete(DeleteBehavior.Cascade);
            review.HasOne<Order>().WithMany().HasForeignKey(r => r.OrderId).OnDelete(DeleteBehavior.Restrict);
            review.ToTable(table => table.HasCheckConstraint("CK_Reviews_Rating", "\"Rating\" BETWEEN 1 AND 5"));
        });

        modelBuilder.Entity<Campaign>(campaign =>
        {
            campaign.Property(c => c.OccasionId).HasMaxLength(40);
            campaign.Property(c => c.Name).HasMaxLength(Campaign.NameMaxLength);
            campaign.Property(c => c.BannerText).HasMaxLength(Campaign.BannerMaxLength);
            campaign.Property(c => c.Accent).HasMaxLength(20);
            campaign.ToTable(table => table.HasCheckConstraint("CK_Campaigns_Dates", "\"StartDate\" <= \"EndDate\""));
        });

        modelBuilder.Entity<DeliveryRule>(rule =>
        {
            rule.Property(r => r.Id).ValueGeneratedNever();
            rule.ToTable(table => table.HasCheckConstraint("CK_DeliveryRules_Row", "\"Id\" = 1 AND \"MinDaysAhead\" BETWEEN 1 AND 14"));
        });

        modelBuilder.Entity<DeliveryDay>(day =>
        {
            day.HasKey(d => d.Date);
            day.Property(d => d.Date).ValueGeneratedNever();
            day.Property(d => d.Kind).HasConversion<string>().HasMaxLength(20);
            day.Property(d => d.Note).HasMaxLength(DeliveryDay.NoteMaxLength);
            day.ToTable(table => table.HasCheckConstraint("CK_DeliveryDays_Limit",
                "(\"Kind\" = 'Limited' AND \"Limit\" BETWEEN 1 AND 1000) OR (\"Kind\" <> 'Limited' AND \"Limit\" IS NULL)"));
        });

        modelBuilder.Entity<AdminAuditEntry>(entry =>
        {
            entry.ToTable("AdminAuditLog");
            entry.Property(e => e.UserName).HasMaxLength(AdminUser.UserNameMaxLength);
            entry.Property(e => e.Action).HasMaxLength(40);
            entry.Property(e => e.Target).HasMaxLength(100);
            entry.Property(e => e.Summary).HasMaxLength(AdminAuditEntry.SummaryMaxLength);
            entry.HasIndex(e => e.At);
        });

        modelBuilder.Entity<Ward>(ward =>
        {
            ward.HasIndex(w => w.Name).IsUnique();
            ward.Property(w => w.Name).HasMaxLength(100);
            ward.ToTable(table => table.HasCheckConstraint("CK_Wards_Ring", "\"Ring\" BETWEEN 1 AND 3"));
        });

        modelBuilder.Entity<Order>(order =>
        {
            order.HasIndex(o => o.Token).IsUnique();
            order.Property(o => o.Token).HasMaxLength(64);
            // Enums as text, not EF's default number, so the rows read plainly in SQL and in the admin later.
            order.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
            order.Property(o => o.PaymentMethod).HasConversion<string>().HasMaxLength(20);
            order.Property(o => o.PaymentStatus).HasConversion<string>().HasMaxLength(20);
            order.Property(o => o.DeliveryWindow).HasConversion<string>().HasMaxLength(20);
            order.Property(o => o.SenderName).HasMaxLength(100);
            order.Property(o => o.SenderPhone).HasMaxLength(10);
            order.Property(o => o.SenderEmail).HasMaxLength(254);
            order.Property(o => o.RecipientName).HasMaxLength(100);
            order.Property(o => o.RecipientPhone).HasMaxLength(10);
            order.Property(o => o.WardName).HasMaxLength(100);
            order.Property(o => o.Street).HasMaxLength(300);
            order.Property(o => o.PackagingName).HasMaxLength(100);
            order.Property(o => o.CardMessage).HasMaxLength(CardMessageRules.MaxLength);
            order.Property(o => o.TrackingCode).HasMaxLength(OrderAdminRules.TrackingCodeMaxLength);
            order.Property(o => o.AdminNote).HasMaxLength(OrderAdminRules.AdminNoteMaxLength);
            order.Property(o => o.CouponCode).HasMaxLength(Coupon.CodeMaxLength);
            order.Property(o => o.AppTransId).HasMaxLength(Services.ZaloPay.AppTransId.MaxLength);
            order.Property(o => o.ZpTransId).HasMaxLength(40);
            // The callback finds the order by this; PostgreSQL lets many rows hold null.
            order.HasIndex(o => o.AppTransId).IsUnique();
            // The admin's day view (M6) lists orders by delivery date; the track page finds one by id and phone.
            order.HasIndex(o => o.DeliveryDate);
            order.Property(o => o.InvoiceCompanyName).HasMaxLength(InvoiceRules.CompanyMax);
            order.Property(o => o.InvoiceTaxCode).HasMaxLength(InvoiceRules.TaxCodeMax);
            order.Property(o => o.InvoiceAddress).HasMaxLength(InvoiceRules.AddressMax);
            order.HasOne(o => o.Ward).WithMany().HasForeignKey(o => o.WardId).OnDelete(DeleteBehavior.Restrict);
            order.ToTable(table =>
            {
                table.HasCheckConstraint("CK_Orders_Money",
                    "\"GoodsVnd\" >= 0 AND \"PackagingFeeVnd\" >= 0 AND \"DeliveryFeeVnd\" >= 0 AND " +
                    "\"DiscountVnd\" >= 0 AND \"DiscountVnd\" <= \"GoodsVnd\" AND " +
                    "\"TotalVnd\" = \"GoodsVnd\" + \"PackagingFeeVnd\" + \"DeliveryFeeVnd\" - \"DiscountVnd\"");
                table.HasCheckConstraint("CK_Orders_TrackingCode", "\"TrackingCode\" IS NULL OR char_length(\"TrackingCode\") BETWEEN 1 AND " + OrderAdminRules.TrackingCodeMaxLength);
                table.HasCheckConstraint("CK_Orders_AdminNote", "\"AdminNote\" IS NULL OR char_length(\"AdminNote\") BETWEEN 1 AND " + OrderAdminRules.AdminNoteMaxLength);
                table.HasCheckConstraint("CK_Orders_Invoice",
                    "(\"InvoiceCompanyName\" IS NULL AND \"InvoiceTaxCode\" IS NULL AND \"InvoiceAddress\" IS NULL) OR " +
                    "(\"InvoiceCompanyName\" IS NOT NULL AND \"InvoiceTaxCode\" IS NOT NULL AND \"InvoiceAddress\" IS NOT NULL AND " +
                    "char_length(\"InvoiceCompanyName\") BETWEEN 1 AND " + InvoiceRules.CompanyMax + " AND \"InvoiceTaxCode\" ~ '^[0-9]{10}(-[0-9]{3})?$' AND " +
                    "char_length(\"InvoiceAddress\") BETWEEN 1 AND " + InvoiceRules.AddressMax + ")");
                table.HasCheckConstraint("CK_Orders_CardMessage", "\"CardMessage\" IS NULL OR char_length(\"CardMessage\") BETWEEN 1 AND " + CardMessageRules.MaxLength);
                table.HasCheckConstraint("CK_Orders_Phones", "\"SenderPhone\" ~ '^0[0-9]{9}$' AND \"RecipientPhone\" ~ '^0[0-9]{9}$'");
            });
        });

        modelBuilder.Entity<OrderItem>(line =>
        {
            line.Property(l => l.Name).HasMaxLength(200);
            line.Property(l => l.Brand).HasMaxLength(100);
            line.Property(l => l.Origin).HasMaxLength(100);
            // Deleting an order deletes its lines; an item that was ever ordered cannot be deleted by accident.
            line.HasOne(l => l.Order).WithMany(o => o.Items).HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Cascade);
            line.HasOne(l => l.Product).WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
            line.ToTable(table =>
            {
                table.HasCheckConstraint("CK_OrderItems_Quantity", "\"Quantity\" > 0");
                table.HasCheckConstraint("CK_OrderItems_UnitPriceVnd", "\"UnitPriceVnd\" >= 0");
            });
        });

        modelBuilder.Entity<Occasion>(occasion =>
        {
            occasion.Property(o => o.Id).HasMaxLength(40);
            occasion.Property(o => o.Name).HasMaxLength(100);
            occasion.Property(o => o.Title).HasMaxLength(200);
            occasion.Property(o => o.Chip).HasMaxLength(100);
            occasion.Property(o => o.Lead).HasMaxLength(1000);
            occasion.Property(o => o.Accent).HasMaxLength(20);
            occasion.Property(o => o.BloomyLink).HasMaxLength(200);
            occasion.Property(o => o.ImagePath).HasMaxLength(300);
        });

        modelBuilder.Entity<ReadyHamper>(hamper =>
        {
            hamper.HasIndex(h => h.Slug).IsUnique();
            hamper.Property(h => h.Slug).HasMaxLength(100);
            hamper.Property(h => h.Name).HasMaxLength(200);
            hamper.Property(h => h.ForWhom).HasMaxLength(100);
            hamper.Property(h => h.PackagingId).HasMaxLength(40);
            hamper.Property(h => h.ImagePath).HasMaxLength(300);
            hamper.HasOne(h => h.Packaging).WithMany().HasForeignKey(h => h.PackagingId).OnDelete(DeleteBehavior.Restrict);
            // A hamper can be on several occasion pages (one pool, decision 2026-11-17): a join table with the two keys.
            hamper.HasMany(h => h.Occasions).WithMany(o => o.Hampers).UsingEntity("ReadyHamperOccasions");
            hamper.ToTable(table => table.HasCheckConstraint("CK_ReadyHampers_BudgetVnd", "\"BudgetVnd\" > 0"));
        });

        modelBuilder.Entity<ReadyHamperItem>(line =>
        {
            line.HasKey(l => new { l.ReadyHamperId, l.ProductId });
            // Deleting a ready hamper deletes its lines; an item that is in a ready hamper cannot be deleted by accident.
            line.HasOne(l => l.ReadyHamper).WithMany(h => h.Items).HasForeignKey(l => l.ReadyHamperId).OnDelete(DeleteBehavior.Cascade);
            line.HasOne(l => l.Product).WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
            line.ToTable(table => table.HasCheckConstraint("CK_ReadyHamperItems_Quantity", "\"Quantity\" > 0"));
        });

        modelBuilder.Entity<HamperItem>(line =>
        {
            line.HasKey(l => new { l.HamperId, l.ProductId });
            // Deleting a hamper deletes its lines; an item that is in someone's hamper cannot be deleted by accident.
            line.HasOne(l => l.Hamper).WithMany(h => h.Items).HasForeignKey(l => l.HamperId).OnDelete(DeleteBehavior.Cascade);
            line.HasOne(l => l.Product).WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
            line.ToTable(table => table.HasCheckConstraint("CK_HamperItems_Quantity", "\"Quantity\" > 0"));
        });
    }
    // The admin's sign-in tables (F56, F69). Plain names with an Admin prefix instead of the framework's AspNet* ones; the
    // three roles are rows of the migration, with fixed ids (AdminRoles.Id), so no seed has to run for a role to exist.
    // Claims and external logins are not used; they stay because the framework's stores expect the tables.
    private static void ConfigureAdminTables(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AdminUser>(user =>
        {
            user.ToTable("AdminUsers");
            user.Property(u => u.UserName).HasMaxLength(AdminUser.UserNameMaxLength);
            user.Property(u => u.NormalizedUserName).HasMaxLength(AdminUser.UserNameMaxLength);
            user.Property(u => u.DisplayName).HasMaxLength(AdminUser.DisplayNameMaxLength);
            // The admin signs in by user name only; no email is asked for or kept.
            user.Property(u => u.Email).HasMaxLength(254);
        });

        modelBuilder.Entity<IdentityRole<int>>(role =>
        {
            role.ToTable("AdminRoles");
            role.Property(r => r.Name).HasMaxLength(20);
            role.Property(r => r.NormalizedName).HasMaxLength(20);
            role.HasData(AdminRoles.All.Select(name => new IdentityRole<int>
            {
                Id = AdminRoles.Id(name),
                Name = name,
                NormalizedName = name.ToUpperInvariant(),
                ConcurrencyStamp = $"peekbox-role-{name.ToLowerInvariant()}",   // fixed, so the migration does not change on every build
            }));
        });

        modelBuilder.Entity<IdentityUserRole<int>>().ToTable("AdminUserRoles");
        modelBuilder.Entity<IdentityUserClaim<int>>().ToTable("AdminUserClaims");
        modelBuilder.Entity<IdentityUserLogin<int>>().ToTable("AdminUserLogins");
        modelBuilder.Entity<IdentityRoleClaim<int>>().ToTable("AdminRoleClaims");
        modelBuilder.Entity<IdentityUserToken<int>>().ToTable("AdminUserTokens");   // the 2-step code's key will live here
    }
}
