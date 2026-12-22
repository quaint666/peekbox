namespace Peekbox.Web.Navigation;

// The ids that addresses jump to (/builder#chon-mon), written once for the views that set them and the code that links
// to them. The scripts in Scripts/ use some of them too; SeamsTests checks that every id a script asks for is on a page.
public static class Anchors
{
    public const string Items = "chon-mon";        // step 2 on /builder: the item list
    public const string Packaging = "dong-goi";    // step 3 on /builder
    public const string ItemBuy = "them";          // the add control on an item's page
    public const string Together = "hay-di-cung";   // "Hay đi cùng" on an item's page
    public const string ItemDescription = "mo-ta";        // the four sections of an item's page, one after another
    public const string ItemSafety = "thanh-phan";
    public const string ItemDelivery = "giao-hang";
    public const string ItemReviews = "danh-gia";
    public const string BudgetCard = "buoc-1";     // step 1 on /builder: the budget and date card
    public const string Coupon = "ma-giam-gia";    // the discount code field in the cart
    public const string Occasions = "cho-tung-dip"; // "Cho từng dịp" on the home page: the six occasion cards

    public const string Suggest = "goi-y";          // the suggestion list under step 2's search field

    public const string ReviewPackaging = "cach-goi";   // the packaging card on the review page
    public const string ReviewLines = "cac-mon";        // the list of items on the review page
    public const string ReviewLate = "het-han";         // the alert that names the late items
    public static string AskRemove(string slug) => "bo-" + slug;   // one line's "Bỏ … khỏi hộp?" question

    public static string ItemCard(string slug) => "mon-" + slug;   // one card in the item list, one line on the review page

    // On an occasion page: the slip of the chosen hamper (a refused "Chọn hộp này" comes back to it).
    public const string HamperSlip = "occ-slip";

    // The start of the ids inside one hamper's control and its question popover.
    public static string HamperCard(string slug) => "hop-" + slug;

    public static string HamperReplace(string slug) => "thay-" + slug;

    // "#chon-mon", for an address.
    public static string Link(string id) => "#" + Uri.EscapeDataString(id);
}
