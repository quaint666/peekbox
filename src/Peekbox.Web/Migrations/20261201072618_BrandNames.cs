using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Peekbox.Web.Migrations
{
    /// <inheritdoc />
    public partial class BrandNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The seed only fills an empty table, so a database made before the invented brands still has "Thương hiệu A" to "H".
            // Each line renames the placeholder brand of the listed items and touches nothing else: a brand an admin has typed
            // since is kept, and a new database (no rows yet) is untouched. The slugs are the ones of products.json on 2026-12-01.
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Lò Bánh Nhà Sen' WHERE \"Slug\" IN ('banh-quy-bo', 'banh-quy-yen-mach', 'banh-quy-hop-thiec', 'banh-ngoi-hanh-nhan', 'banh-quy-gung-giang-sinh', 'banh-quy-socola', 'banh-trai-cay-giang-sinh', 'banh-quy-trai-tim') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Tiệm Bánh Ngõ Nhỏ' WHERE \"Slug\" IN ('banh-pia', 'banh-gung', 'banh-dau-xanh', 'banh-com', 'banh-in') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Trà Hiên Xưa' WHERE \"Slug\" IN ('tra-sen', 'tra-o-long', 'tra-lai', 'tra-atiso', 'tra-hoa-cuc', 'tra-o-long-hop-go', 'tra-hoa-hong', 'tra-dau-biec', 'tra-gao-lut', 'tra-o-long-tui-loc', 'tra-gung-mat-ong') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Shan Tuyết Mây Ngàn' WHERE \"Slug\" IN ('tra-shan-tuyet', 'tra-shan-tuyet-co-thu') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Cà Phê Đồi Sương' WHERE \"Slug\" IN ('ca-phe-rang-xay', 'ca-phe-phin-giay', 'ca-phe-arabica-cau-dat', 'ca-phe-chon') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Hạt Nhà Rang' WHERE \"Slug\" IN ('hat-dieu-rang-muoi', 'hat-macca', 'hat-oc-cho', 'hanh-nhan', 'hat-de-cuoi', 'hat-bi', 'hat-dua', 'hat-hon-hop', 'hat-sen-say') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Nắng Vườn' WHERE \"Slug\" IN ('mit-say', 'xoai-say-deo', 'hong-treo-gio', 'chuoi-say', 'cha-la', 'nho-kho', 'dau-tay-say', 'khoai-lang-say') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Mứt Bà Tư' WHERE \"Slug\" IN ('mut-gung', 'mut-dau', 'mut-hat-sen', 'mut-dua', 'mut-me', 'mut-buoi') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Kẹo Làng Cũ' WHERE \"Slug\" IN ('keo-dua', 'keo-lac', 'keo-cu-do', 'keo-gung', 'keo-siu-chau', 'keo-gay') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Ong Rừng U Minh' WHERE \"Slug\" IN ('mat-ong-hoa-nhan', 'mat-ong-hoa-ca-phe', 'mat-ong-rung') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Đất Mũi Gia Vị' WHERE \"Slug\" IN ('muoi-tom-tay-ninh', 'tieu-den-phu-quoc') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Cacao Bến Tre' WHERE \"Slug\" IN ('socola-den-ben-tre', 'socola-hanh-nhan', 'socola-hop-qua', 'socola-truffle-hop-tim', 'keo-nama-socola', 'socola-xu-giang-sinh', 'socola-sua-hat-phi', 'socola-trang-dau') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Yến Sào Hải Đăng' WHERE \"Slug\" IN ('yen-sao-50g', 'yen-sao-100g', 'nuoc-yen-6-hu') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Thảo Dược Sơn Nhân' WHERE \"Slug\" IN ('hong-sam', 'dong-trung-ha-thao', 'linh-chi') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Khô Sông Nước' WHERE \"Slug\" IN ('kho-bo', 'cha-bong', 'tom-kho', 'ca-com-kho') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Bếp Gác Núi' WHERE \"Slug\" IN ('lap-xuong', 'thit-gac-bep') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Đồng Quê Vàng' WHERE \"Slug\" IN ('gao-st25', 'mien-dong') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Hũ Vạn Phúc' WHERE \"Slug\" IN ('nuoc-mam-nhi', 'dau-lac') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Vườn Nhà Ép' WHERE \"Slug\" IN ('nuoc-ep-nho', 'sua-hat', 'siro-dau', 'cacao-nong') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Hương Lặng' WHERE \"Slug\" IN ('nen-thom', 'tinh-dau', 'xa-phong-thao-moc', 'kem-duong-tay', 'nen-thom-que', 'nen-thom-hoa-hong') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Giấy Mực Tiệm' WHERE \"Slug\" IN ('so-tay-but', 'lich-tet', 'bao-li-xi', 'thiep', 'but-may', 'hop-but-go', 'the-danh-dau-sach') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Gốm Lụa Xưa' WHERE \"Slug\" IN ('khan-lua', 'am-chen-bat-trang', 'ly-su', 'tui-vai-theu', 'ly-doi') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Lò Trăng Rằm' WHERE \"Slug\" IN ('banh-trung-thu-thap-cam', 'banh-trung-thu-hat-sen', 'banh-trung-thu-deo', 'banh-trung-thu-chay', 'banh-trung-thu-tuyet-xoai', 'banh-trung-thu-yen-sao') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Đèn Lồng Phố Cổ' WHERE \"Slug\" IN ('den-ong-sao', 'trong-ech', 'den-keo-quan') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
            migrationBuilder.Sql("UPDATE \"Products\" SET \"Brand\" = 'Quà Mùa Lễ' WHERE \"Slug\" IN ('vong-thong-mini', 'ly-giu-nhiet', 'tat-giang-sinh', 'hop-nhac', 'hoa-hong-say', 'gau-bong-nho') AND \"Brand\" ~ '^Thương hiệu [A-H]$';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: the old placeholder of each item is not kept.
        }
    }
}
