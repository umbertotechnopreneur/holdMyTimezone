# Windows upgrade validation

Use a disposable Windows profile and synthetic cities, schedules, and history. Keep existing user profiles and installations out of this procedure. Use signed packages for both the baseline and the replacement. Record the two source revisions, package versions, architectures, publisher subjects, signatures, and SHA-256 checksums before installing anything.

| Windows target | Route | Required checkpoints |
| --- | --- | --- |
| Windows 11 x64 | Portable ZIP to portable ZIP | Extract to staging and replace the binaries at the existing installation path after exiting the app. Complete the continuity and recovery checks. |
| Windows 11 ARM64 | Portable ZIP to portable ZIP | Repeat on native ARM64. Verify native execution and the ARM64 shared runtime. |
| Windows 11 x64 | Per-user MSI to newer MSI | Upgrade in the same profile. Verify a single installed entry, the existing Start menu route, prerequisites, continuity, and installer rollback. |
| Windows 11 ARM64 | Per-user MSI to newer MSI | Repeat on native ARM64. Verify the architecture of the application, installer payload, and shared runtimes. |

## Continuity and recovery

1. Start the baseline in its intended channel. Configure a home city, a different astronomy observer, two additional clocks, a schedule with an overnight shift and a dated exception, and a distinct layout including a minimized widget. Confirm and record the synthetic activity history and settings before updating.
2. Exit the application and upgrade using the route in the matrix. Verify the target version in About, the same data root and installation identity, and that a second launcher invocation uses the existing runtime. Compare the synthetic history, city order, observer, schedules, and window appearance and placement with the baseline.
3. On a disposable copy, verify that a profile with the required shared .NET 10 Runtime and Windows App Runtime can start without network access. Repeat with each missing prerequisite and verify the actionable startup or installer message and data continuity after it is installed. Verify the portable folder carries no private .NET runtime.
4. On a separate disposable copy, seed settings and a last good settings backup. Damage the active settings. Decline recovery and verify the damage is retained and startup reports the issue. Accept recovery, verify that the original is preserved separately, and confirm the existing history still opens. Repeat with an invalid backup and verify visible and durable reporting.
5. Verify recovery from a failed replacement. For portable, restore the previously verified binaries to the original path without replacing the data directory. For MSI, induce a controlled Windows Installer failure in the disposable profile and verify rollback before retrying. Compare the synthetic settings and history after recovery.

Keep per-target validation evidence with the current local delivery artifacts. This checklist covers the portable and per-user MSI channels. Microsoft Store and MSIX have a separate delivery procedure.
