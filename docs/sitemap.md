# Sitemap

The addresses of the pages built so far are in `src/Peekbox.Web/Navigation/SiteLinks.cs`, and `RoutesTests` lists every one; every page below is built. `{slug}` and `{token}` mean one page that serves many items, posts or orders.

```
Peekbox
├── Trang chủ ................................ /
├── Hộp quà theo dịp ......................... /dip/{id} (tet, valentine, phu-nu, trung-thu, 20-11, giang-sinh)
│   ├── Một hộp (photo, a strip of the items, the packing slip, other hampers of the same budget) ... /hop/{slug}
│   └── "Chọn hộp này" fills the box and opens /builder
├── Tạo hộp quà (ngân sách, ngày giao) ...... /builder
│   ├── Chọn món ............................. /builder/chon-mon
│   ├── Món (item detail) .................... /items/{slug}
│   └── Xem lại hộp quà (step 3) ............. /builder/review
│       └── Giỏ hàng ......................... /cart
│           └── Đặt hàng ..................... /checkout
│               ├── Món vừa hết hàng ......... /checkout/soldout
│               └── Xác nhận đơn hàng ........ /orders/{token}
│                   ├── Lịch giao (tệp .ics) . /orders/{token}/delivery.ics
│                   └── Thanh toán thất bại .. /orders/{token}/payment
├── Giới thiệu và cam kết .................... /about
├── Blog ..................................... /blog
│   └── Bài viết ............................. /blog/{slug}
├── Điều khoản và bảo mật .................... /legal
├── Tra cứu đơn hàng ......................... /track
├── Không tìm thấy trang (404) ............... any unknown address
└── Quản trị ................................. /admin (goes to the orders)
    ├── Đăng nhập ............................ /admin/login
    ├── Đơn hàng ............................. /admin/orders
    ├── Phiếu giao hàng ...................... /admin/delivery
    ├── Món hàng ............................. /admin/items
    │   ├── Xuất CSV ......................... /admin/items/export.csv
    │   └── Nhập từ CSV ...................... /admin/items/import
    ├── Giới hạn giao hàng ................... /admin/cutoffs
    ├── Chiến dịch theo dịp .................. /admin/campaigns
    ├── Mã giảm giá .......................... /admin/coupons
    ├── Đánh giá ............................. /admin/reviews
    ├── Thống kê ............................. /admin/stats
    ├── Nhân viên (chủ cửa hàng) ............. /admin/users
    ├── Cài đặt (chủ cửa hàng) ............... /admin/settings
    ├── Nhật ký thay đổi (chủ cửa hàng) ...... /admin/audit
    ├── Tài khoản ............................ /admin/account
    │   └── Bật xác thực 2 bước (chủ cửa hàng) ... /admin/account/2fa
    └── Không có quyền (403) ................. /admin/denied
```

For search engines (not pages): `/robots.txt` allows everything and names the sitemap; `/sitemap.xml` lists the home page, the builder, About, Legal, the blog and its posts, each occasion, ready hamper and item (not the cart, checkout, orders, track, admin or the health check).

**Menus.** Header: Trang chủ, Tạo hộp quà, Dịp, Giới thiệu, Blog, Tra cứu đơn hàng, plus cart and theme. "Dịp" has no page of its own: it goes to `/#cho-tung-dip` (the six cards on the home page), and a menu under it opens on hover or keyboard focus with the six occasion pages (on a phone they are listed under it). On a phone the same links open as a column under the header from the menu button (mockup state 21). Footer: Tạo hộp quà, Giới thiệu, Blog, Tra cứu đơn hàng, the six occasions, and Điều khoản · Chính sách bảo mật in one small line at the bottom. The terms and the privacy link jump to a text on `/legal` (`/legal#dieu-khoan`, `/legal#bao-mat`). "Cam kết" is not a menu item or a footer link: the commitments are a part of the About page (`/about#cam-ket`, linked from the home page's "Xem cam kết" button). The header shows its links in a row from 1100 px wide; below that they are in the menu. In the admin, the sidebar ends with an account chip with the logout button; on a phone it is an initials button that opens a small menu (mockup state 23).

**Occasion path.** Home (occasion card) → Occasion page → (a hamper's page) → "Chọn hộp này" → Builder, then the main path. Step 2 of the builder links to the season's occasion page ("Xem hộp quà có sẵn").

**Main customer path.** Home → Builder → (Item) → Review → Cart → Checkout → Confirmation. There are back links at every step.

## Breadcrumbs

Every customer page but the home page, the builder's three steps (`/builder`, in the header: decision 2026-12-19; `/builder/chon-mon` and `/builder/review`, which have the step strip: decisions 2026-12-20 and 2026-12-21) the cart (decision 2026-12-20) and the error pages shows one trail under the header (`Crumbs.Trail` in the view; the last step is the page itself).

| Page | Trail |
|---|---|
| `/blog` | Trang chủ › Blog |
| `/blog/{slug}` | Trang chủ › Blog › the post's title |
| The demo notice (not the checkout form: decision 2026-12-20; not `/checkout/soldout`: decision 2026-12-22) | Trang chủ › Giỏ hàng › Thanh toán |
| `/orders/{token}`, `/orders/{token}/payment` | Trang chủ › Tra cứu đơn hàng › Đơn hàng {number} |
| `/checkout` (and the sold-out and demo notices) | Trang chủ › Giỏ hàng › Thanh toán |
| `/orders/{token}` (not the payment-failed page: decision 2026-12-20) | Trang chủ › Tra cứu đơn hàng › Đơn hàng {number} |
| `/track` | Trang chủ › Tra cứu đơn hàng |
| `/about` | Trang chủ › Giới thiệu |
| `/legal` | Trang chủ › Điều khoản và bảo mật |
| `/dip/{id}` (`?ngan-sach={budget}` shows one budget, `?hop={slug}` opens one hamper's slip) | Trang chủ › the occasion |
| `/hop/{slug}` | Trang chủ › the occasion › the hamper |
| `/items/{slug}` | Trang chủ › Tạo hộp quà › the item's category (`/builder/chon-mon?category=`) › the item |
