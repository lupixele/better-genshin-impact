# Komagaya inventory reporting time agreement

## Single business time

- Inventory reporting only uses `RecordedAt` (`recordedAt` in the exchange file), which indicates the time when the inventory total was actually collected or confirmed by the user, regardless of OCR, interface, script and other acquisition methods.
- Field is required, use time text with time zone, for example `2026-10-28T12:00:00+08:00`. Internally stored as UTC.
- Do not use sending, receiving, file modification or import time instead of actual recording time; records that are missing, cannot be parsed, are missing time zone, or are more than five minutes later than the local time will not be adopted.
- Incremental `RecordedAt` indicates the actual time of change, which is also required.
- The receiving time is only used for event tracing and repeated reporting statistics, and does not participate in inventory freshness and verification judgments.

## Inventory and Verification

- Records older than the currently confirmed inventory, or records with inconsistent quantities and expired batches at the same time, will be treated as inventory conflicts.
- The reporting record time must be strictly later than the occurrence time of all increments to be verified for the item in order to complete this round of verification; the order cannot be determined at the same time, and automatic verification will not be performed.
- If the increment coincides with the confirmed inventory, it will be rejected and the order will be unclear; the script must retain the actual collection accuracy and not be rewritten to the sending time.
- When the increment to be verified cannot be covered, the original confirmed inventory and events to be verified will be retained.
- After the legal new inventory record updates the quantity and verifies the increment, the item's backlog error is filed and merged into a Warning, which prompts "There was an error, and the current quantity has been verified." Retain original evidence of errors; duplication of old records does not serve as new verification.
- Manually confirm the application submission time, archive relevant errors according to existing rules, terminate unfinished verification, and do not overwrite completed verification results.

## Swap file standard

- The exchange file uses `format=BetterGI.AccountRecords`, `version=1`, and the business time field for inventory records and increments is `recordedAt`.
- The presence of `verifiedAt` in an inventory record or increment rejects the import, including cases where the value is null.
- `recordedAt` Verify according to unified rules, not based on the current time.
