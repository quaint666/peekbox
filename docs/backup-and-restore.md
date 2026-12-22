# Backup and restore

Last edited: 2026-12-22

What is kept, what a restore must bring back, and the two commands to take and restore a dump. Tags: `[verified]` = seen in real output on this machine, `[stated]` = read in the homelab repository (`~/ansible-homelab`, not seen live), `[seen 2026-12-05]` = in output from the hosts that the owner pasted, `[inferred]` = reasoned, not seen.

## What there is today
- **Staging** (`dellstaging`, a VM on the Dell OptiPlex) has the nightly Proxmox backup of the whole VM `[stated]` and no database dump of its own `[seen 2026-12-05: no timer]`. The data is sample data, so a restore of staging is a rebuild.
- **Production** (`dellapps`) is dumped every 6 hours `[seen 2026-12-05: `peekbox-backup.timer` and the files]` to `/mnt/data/backups/peekbox`, 28 kept `[stated]`; a second machine pulls them every hour, keeps 7 days and mirrors them to a second site `[stated]`. The VM is also in the nightly Proxmox backup `[stated]`. The dumps are not encrypted and hold the buyers' personal data.

## What a restore must bring back
Everything is in the one PostgreSQL database `[verified: the tables below, on a local copy]`:
- the orders (buyer's name, phone, email, address, the items, the status), the shop's catalogue and the admin accounts;
- the **data-protection keys** (`DataProtectionKeys`): they make the admin's sign-in cookie, the anti-forgery tokens and the TempData cookie. They are in the database on purpose (`Program.cs`), so a restored database brings them back and open forms keep working. With a certificate set they are encrypted, and the certificate is needed to read them (below);
- `__EFMigrationsHistory`: the migration bundle reads it. After a restore it must say "No migrations were applied" `[verified]`.

Not in the database: the application image (pinned by digest in the homelab repo) and the settings (`ConnectionStrings__Default`, `Shop__*`, `Site__BaseUrl`, the admin owner's `Admin__Owner*`, `Admin__TotpKey`, `Payment__Mode` and `ZaloPay__*`, `Email__*`, the keys' certificate `DataProtection__Certificate*`), which are environment variables in the homelab's compose file and vault. A restore of the data alone does not bring those back; without the same `Admin__TotpKey`, stored 2-step secrets cannot be used.

## The certificate of the data-protection keys
- With `DataProtection__CertificatePfx` and `DataProtection__CertificatePassword` set, a restore needs the same certificate. Without it, or with another, the site still starts and serves, but logs errors about the key it cannot read, makes a new one, and refuses what the old one signed: admins sign in again and open forms fail once `[verified 2026-12-05 in local containers]`.
- Keys stored before the certificate was set stay unencrypted and in use until their rows are removed. A dump or a machine image from before that removal brings them back, so remove them again before opening a site restored from one (the homelab repository has the script).

## After any restore
A backup taken before an order was anonymised brings the data back: run `docs/anonymise-order.md` again for the orders written down since, before opening the site.

## Restore a production dump
The scheduled dumps are plain SQL, gzipped (`peekbox-<UTC time>.sql.gz`), not the format of the commands below `[stated]`. Restore one into an empty database: `gzip -dc <dump> | docker exec -i <db container> psql -U quaint -d <empty database> -v ON_ERROR_STOP=1 --single-transaction` `[inferred: not run]`. The homelab's `scripts/peekbox_restore_test.sh` proves the newest dump; it passed on `peekbox-20261205T003003Z`, with no migration to apply, and again on `peekbox-20261205T092353Z`, taken after production's unencrypted key was removed `[stated: the homelab session, from the owner's output, 2026-12-05]`.

## Take a dump by hand and restore it (staging)
Run from the host with the names of the staging stack (`peekbox_staging_db`, user `quaint`, database `peekbox`) `[stated]`; the same two commands were run against a local container, `peekbox-pg`, and the row counts matched `[verified]`.

```bash
# take: a compressed dump, no owners (the restoring role differs)
docker exec peekbox_staging_db sh -c 'pg_dump -U quaint -d peekbox --format=custom --no-owner --no-privileges -f /tmp/peekbox.dump'
docker cp peekbox_staging_db:/tmp/peekbox.dump ./peekbox-$(date +%F).dump

# restore into an empty database (never into one in use)
docker cp ./peekbox-2026-11-30.dump peekbox_staging_db:/tmp/peekbox.dump
docker exec peekbox_staging_db sh -c 'createdb -U quaint peekbox_restore && pg_restore -U quaint -d peekbox_restore --no-owner --exit-on-error /tmp/peekbox.dump'
```

Then check before switching anything over: the row counts of `Orders`, `Products` and `DataProtectionKeys` against the original, and the migrate job (`/app/efbundle` with `ConnectionStrings__Default` pointing at the restored database) must end with "No migrations were applied" `[verified locally with dotnet ef]`. Switching the app to it means renaming the databases or changing the connection string, which is the homelab's play and the operator's to run.

## What this does not cover
- The dump holds personal data (names, phones, addresses). Keep it off shared drives, and delete the copy once the check is done.
- Staging has no scheduled dump. How long order data is kept is the retention decision in `docs/decisions.md`; the dumps age out on their own schedule.
- Putting a restored database back into service on a real host has not been done `[unverified]`. The by-hand commands above were run only on a local container of PostgreSQL 18, not again on 19.
