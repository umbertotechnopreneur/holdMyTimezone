# Sentry build configuration

Sentry destinations are not stored in this repository. On Windows, the build reads the current user's generic credential `VibeWare/Production/Sentry/holdmytimezone` or the `HOLDMYTIMEZONE_SENTRY_DSN` process environment variable. The credential belongs to that Windows account on that PC. On Linux or a separate CI runner, supply the destination through `HOLDMYTIMEZONE_SENTRY_DSN` from an approved local secret store. Do not commit its value or put it on a command line.

The build requires PowerShell 7 (`pwsh`). It writes a generated C# constant in the project's ignored intermediate directory. The value is still recoverable from a distributed executable or assembly; keep build intermediates out of Git and release artifacts. The build stops if no destination is configured. Set `VIBEWARE_ERROR_REPORTING=off` only when deliberately building without reporting. The same setting disables reporting at runtime.

The build configuration for a hosted runner must be set up separately; this repository does not store or provision it.

## Check the local configuration

Run the preflight using the same inputs as the project.

```powershell
pwsh -NoProfile -File ./scripts/Generate-SentryBuildConfig.ps1 -CheckOnly -CredentialTarget VibeWare/Production/Sentry/holdmytimezone -EnvironmentName HOLDMYTIMEZONE_SENTRY_DSN
```

The preflight reports the source and state of the configuration without generating a file or printing the destination. The app checks its embedded destination and runtime opt-out separately. The envelope release identifies the entry assembly version. About shows the version from the build manifest.

For a configured Debug build, `HoldMyTimezone.exe --sentry-test-event` sends one labeled event in the `synthetic-test` environment and exits. It uses a fixed synthetic payload. Exit code 0 records HTTP acceptance. Exit code 2 means the check was disabled or transport failed.

The fatal reporter records the newest transport outcome and event ID in `sentry-transport-status.txt` beside the emergency log. HTTP acceptance confirms that the endpoint accepted the request. Check for the corresponding event ID in the Sentry project to confirm ingestion.
