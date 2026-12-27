# Session state

## Next session: start here

All segments of the plan (`PLAN.md`) are implemented, and tested in the virtual machine. The library is finished before FamilyLinkWindows goes on: _`P7`_ (before and after installing), then a review by two fresh reviewers, then CI. Publishing waits until FamilyLinkWindows is almost done. The review is done, and what it found is fixed (_`P8`_). _`P9`_ (directories to work in) is done too, so nothing is left to build. Next step: FamilyLinkWindows goes on, and uses the library. Publishing follows when that is almost done. CI passed on `develop`, with all real services on GitHub's Windows machine. On `master` it fails until the first merge, as the solution there is empty.

Next free: D98, S2, P10, O9, L1, R12, H1, K1

## Open questions

None.

## Waiting on me

Nothing.

## Running

Nothing.

## History

- 2026-12-26: repository created from the .NET template, with the Default and Advanced workflows.
- 2026-12-26: _`P1`_ approved, as step 3.1 of the FamilyLinkWindows plan: "Approve and commit".
- 2026-12-26: _`P1`_ implemented. All 49 tests passed in the virtual machine, and the example came back by itself after a restart of Windows. Approved: "Approve and commit".
- 2026-12-26: _`P4`_ (instances) approved, with _`R1`_ and _`R2`_: "Approve and commit". The spike of _`P2`_ got its go-ahead.
- 2026-12-26: spike of _`P2`_ run: the approved copy can report back, and Windows starts failed work again when it reports an exit code.
- 2026-12-26: _`P4`_ implemented. All 88 tests passed in the virtual machine, and both services came back after a restart of Windows. Approved: "Approve and commit".
- 2026-12-26: _`P2`_ approved: "Approve and commit".
- 2026-12-26: _`P2`_ implemented. All 128 tests passed in the virtual machine, and so did the approval prompt and the clean-up at a restart, by hand. Approved: "Approve and commit".
- 2026-12-26: _`P3`_ (accounts) approved, with _`R3`_ and _`R4`_: "Approve and commit".
- 2026-12-26: _`P3`_ implemented, with _`D49`_ and _`D50`_. All 145 tests passed in the virtual machine, and everything they left could be removed after a restart of Windows. Approved: "Approve and commit".
- 2026-12-26: _`P6`_ (help) and _`P5`_ (several services) approved, with _`R5`_ and _`R6`_: "Approve and commit".
- 2026-12-26: _`P6`_ implemented, and tried on Windows. The tests with real services were not run for it, and run again with _`P5`_. Approved: "Approve and commit".
- 2026-12-26: _`P5`_ implemented. All 213 tests passed in the virtual machine, and so did Ctrl+C, the approval prompts and the clean-up after a restart, by hand. Approved: "Approve and commit".
- 2026-12-26: _`P7`_ (before and after installing) approved, with _`R7`_: "Approve and commit". First push of `master` and `develop` to GitHub: "Push both".
- 2026-12-27: _`P7`_ implemented, with _`D70`_. All 225 tests passed in the virtual machine, and so did the question before uninstalling, by hand. Approved: "Approve and commit". The review by two agents got its go-ahead.
- 2026-12-27: two agents reviewed the whole library (`0ac21cf`), with 26 findings. Its questions are answered.
- 2026-12-27: _`P8`_ (what the review found) approved, with _`R9`_, and _`S1`_ again with _`R8`_ and _`D71`_: "Approve and commit".
- 2026-12-27: _`P8`_ implemented. All 257 tests passed in the virtual machine. A window after the approval prompt was hidden there, and is visible since, checked by hand. Approved: "Approve and commit".
- 2026-12-27: fast path: a program stopped through its cancellation token no longer reports a failure by chance, which had failed a test in CI. Approved: "Approve and commit".
- 2026-12-27: _`P9`_ approved, with _`D88`_ (SPEC.md): "Approve and commit".
- 2026-12-27: _`P9`_ implemented. All 295 tests passed in the virtual machine, and a user without rights could not open, change or replace the directories there, checked by hand. Approved: "Approve and commit".
