# Inventory data management memo

## UID list source (2026-10-31)

Press [Instances, Accounts and Routes CD Coordinated Design 4.9](instance-account-model.md#49-狛荷屋的-uid-列表) to modify. The code has been implemented on 2026-11-01 and is pending user acceptance.

- Kogaya no longer maintains its own UID list. The UID drop-down box lists the accounts filled in with UID in the Pulonia account directory, displayed as "Name (UID)", in the same order as the account list; the current account of this instance is selected by default when the page is opened. Accounts without UID do not appear.
- Delete the "Add UID" pop-up window, change it to "Manage Account", and jump to the Pulonia account page. Adding a new UID means adding an account on the account page.
- Deleting the UID and deleting the account on the account page will also delete the account's Kogaya record. Kogaya's account menu only retains "Clear Inventory Records".
- When the UID is modified on the account page, the account's Kogaya data directory will be renamed accordingly; if the new UID already has Kogaya data, the modification will be refused (Overall Design 4.1).
- When importing the exchange file, if the UID in the file is not in the account directory, it will prompt "Create an account with "account tail number 5678" and import it?". After confirmation, create an account first and then import it.
- The data directory `User/AccountRecords/<uid>/` and its format remain unchanged. `InventoryStore` The UID is no longer enumerated from the directory name, but the UID in the account directory is passed in from the page.
- Komaheya uses `IPuloniaAccountService` to read the account list and subscribe to account changes. Kogaya relies on Pulonia Account Services, but not vice versa. When the UID is modified or the account is deleted, Pulonia uses extension point `IPuloniaAccountDataHandler` to allow Komaharaya to rename or delete the data directory. Komaharaya’s implementation is `AccountRecordsAccountDataHandler`.
- UID list only comes from account directory. When there is data in `User/AccountRecords/<uid>/` on the disk, but the UID is not in the account directory, Komahaya will not display the data and will not automatically create an account; to continue viewing, create a new account with the UID on the account page.

## Confirmed processing rules (2026-10-29)

- When the inventory is not confirmed, the signed delta is still retained. The table only displays the increase and decrease, and no zero inventory is established. The JSON export still only contains confirmed inventory.
- Failed delta can be re-verified; with the same number of failed merges, the corresponding error will be archived if successfully received after correction or external conditions change. The same content of the received event is retransmitted to eliminate duplication, and content changes are reported as conflicts, without overwriting or repeated accumulation.
- Use the actual occurrence or collection time for reporting, retain sufficient accuracy, and do not replace it with batch sending time. The total inventory must be strictly later than the delta it covers; same time prompts are unknown.
- Expiration information is a built-in, optional hidden field by default and is not controlled through the supplementary dictionary. When there is expiration information, expand the batch editing of quantity and expiration time in the existing editing pop-up window; some inventory is allowed to have no expiration time indicated, and the total batch quantity must not be greater than the total number.
- The deduplication certificate will not be separated into independent files for the time being. Historical IDs are deleted after successful archive cleanup; delta credentials that are strictly covered by the confirmed inventory can be cleaned up, and old delta replays may be changed to premature rejections. Valid deltas that are not overwritten remain deduplicated. Failed complete inventory reporting fingerprints are temporarily retained.
- The old version of delta credentials is an irreversible hash; it can be migrated when there is a corresponding event. Credentials that have lost events are conservatively retained and cannot be deleted after guessing the time.

## Prompt after historical error verification

- After receiving the new effective total inventory normally, the item's unarchived Error is converted to historical evidence, the current error object is removed, and merged into `VerifiedErrorWarning` Orange Lamp.
- It indicates that the current quantity has been verified, but it does not mean that the original error is correct. Warning confirms archiving; subsequent new errors will remain red. Duplicate old inventory does not trigger verification.

## Multiple event display

- Card capture event content summary; archive and discard the entire verification display version in the storage lock, and any content changes will reject the entire operation. Discarding only affects errors captured by the card. Errors added later are retained.
- Incremental errors with legal occurrence times are only lifted by strictly later confirmed inventory; missing, illegal or advanced incremental times are not treated as permanent blocking conditions and can still be verified by valid inventory. Old events are judged to be compatible with the original time evidence.

- The form status light continues to display according to the priority of errors, overdue verification, reminders, other pending verification, and completion.
- At the bottom, all unfiled items of the current items are displayed in the height-limited scroll area; errors and reminders are merged separately, and other statuses are displayed in cards according to event types.
- Card operations have fixed account, item and event IDs; old card requests become invalid after refreshing or switching targets. It cannot be archived pending verification, and the original blocking rules will still be retained for completed events.
- Steps 09 to 11 construct the same moment resin and five types of events exist at the same time for manual inspection coverage and independent operation.

## This round of review fixes

- UID switching retains public settings, and the latest value is read before setting modifications; repeated acquisition failures are merged and error associations are retained; the interface for adding UIDs is verified to be consistent with the service layer (the interface for adding UIDs has been replaced by the "UID list source" above, and new UIDs are changed to the account page).
- `ResolveAsync` Removed useless `displayedEventId` parameters, retaining `eventVersions`; check for rejecting exceptions moved outside the lock, returned as a failed Task, and updated test name.
- All page setting commands read, modify and save the latest settings in the storage lock; the upper limit is retained for confirmation after being read from the disk, and the value is compared in the lock when submitted. If there are changes, saving and cropping are rejected.
- Batch incremental reporting only reads the item dictionary once. The archive save only merges the change date, and the cutting date is recorded with the main inventory. The recovery basis is revoked after cleaning and backup deletion are completed; the loading history is still used for deduplication and retention upper limit determination.

## Suspended matters

- The supplementary dictionary may consider adding extended parameters that are only for recording, do not automatically generate expiration-style grouping management, and do not implement universal dynamic headers in this round.
- After the requirements are verified, the increment (for example, +5) can be used to judge compliance; the details of reporting errors involving negative numbers are left to the requirements module and will not be implemented in this round.
- The JSON exchange file is not changed in this round. It is only exported to confirm the purpose of inventory. The export is not regarded as a complete status backup.
