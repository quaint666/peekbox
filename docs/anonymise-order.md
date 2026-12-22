# Anonymising an order by hand

Last edited: 2026-12-22

The privacy page (sections 5 and 7) promises that, on request, the personal data of an order is anonymised by hand: Peekbox answers within 2 working days and does it within 20 days of confirming who is asking. The order's number, items, amounts and dates stay, for the accounts. The site has no button for this; it is SQL the operator runs. Anonymising orders after 10 years is a different job and is not built (`docs/repo-review.md`).

It cannot be undone, except by restoring a backup.

## Before
1. **Confirm who is asking,** for example from the phone number on the order.
2. **Find their orders.** Look under both phones; a person can be the buyer of one order and the recipient of another. On production (`dellapps`), with their number in place of the example:

```bash
sudo docker exec -i peekbox_db psql -U quaint -d peekbox -v ON_ERROR_STOP=1 -v phone=0900000000 <<'SQL'
SELECT "Id", "CreatedAt", "Status", "PaymentStatus", "SenderName", "SenderPhone", "RecipientName", "RecipientPhone", "InvoiceCompanyName" IS NOT NULL AS invoice
FROM "Orders" WHERE "SenderPhone" = :'phone' OR "RecipientPhone" = :'phone' ORDER BY "Id";
SQL
```

If they are only the recipient, the buyer's details are not theirs: take the three `"Sender…"` lines out of the command below.

## Anonymise one order
`order_id` is the number without `PEEK` and its zeros (`PEEK000123` is `123`). Run it once for each order.

```bash
sudo docker exec -i peekbox_db psql -U quaint -d peekbox -v ON_ERROR_STOP=1 -v order_id=123 <<'SQL'
UPDATE "Orders" SET
  "SenderName" = '(đã ẩn danh)',
  "SenderPhone" = '00' || lpad(floor(random() * 100000000)::int::text, 8, '0'),
  "SenderEmail" = '',
  "RecipientName" = '(đã ẩn danh)',
  "RecipientPhone" = '00' || lpad(floor(random() * 100000000)::int::text, 8, '0'),
  "Street" = '(đã ẩn danh)',
  "CardMessage" = NULL,
  "TrackingCode" = NULL,
  "AdminNote" = NULL
WHERE "Id" = :order_id
  AND ("Status" = 'Delivered' OR ("Status" = 'Cancelled' AND "PaymentStatus" <> 'Paid'));
SQL
```

It must answer `UPDATE 1`. `UPDATE 0` means nothing changed: there is no such order, it is not finished yet, or it was cancelled after payment and the refund is not recorded. Finish that first.

- **The phones become random numbers starting `00`.** The column needs ten digits. One shared placeholder would count as a returning customer in the stats, and a number made from the order number would let anyone open the order from the track page.
- **The tracking code and the shop's note are cleared** because the code leads to the courier's record and the note is free text.
- **The ward stays.** The street and house number go.

## Only if they apply
**A company invoice was asked for.** If no invoice was issued, clear it; an issued invoice is an accounting record and stays.

```bash
sudo docker exec -i peekbox_db psql -U quaint -d peekbox -v ON_ERROR_STOP=1 -v order_id=123 <<'SQL'
UPDATE "Orders" SET "InvoiceCompanyName" = NULL, "InvoiceTaxCode" = NULL, "InvoiceAddress" = NULL WHERE "Id" = :order_id;
SQL
```

**They ask for their reviews to be removed too.** The audit log's lines about a review hold the display name, so they are reworded first.

```bash
sudo docker exec -i peekbox_db psql -U quaint -d peekbox -v ON_ERROR_STOP=1 -v order_id=123 --single-transaction -f - <<'SQL'
UPDATE "AdminAuditLog" SET "Summary" = 'đánh giá đã xoá theo yêu cầu'
WHERE "Target" IN (SELECT 'review:' || "Id" FROM "Reviews" WHERE "OrderId" = :order_id);
DELETE FROM "Reviews" WHERE "OrderId" = :order_id;
SQL
```

## Outside the database
- **The shop's mailbox:** delete the notice about the order, which holds everything the buyer typed.
- **Resend** sent that notice and the buyer's confirmation, and a **courier** may have been given the recipient. Ask each to delete what it holds; how long either keeps it was not checked.
- **ZaloPay** is sent the order number and amount, no name, phone, email or address.
- **Write down the order number and the date,** somewhere outside this database. A restore from an older backup brings the data back, and this has to be run again.

## Backups
They are not edited; the data leaves them as they age out `[stated: the homelab repository's settings, read 2026-12-05]`: the database dumps on `dellapps` (the newest 28, seven days) on the backup machine that pulls them and its mirror at a second site (seven days), and the nightly backups of the whole VM on the backup server (7 daily, 4 weekly, 3 monthly), so about three months in all.
