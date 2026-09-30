# Rename the application to Veylo

This execution plan follows `.agents/PLANS.MD`.

## Purpose and context

The user selected Veylo as the application name for their future GitHub repository. Rename the solution, eight project directories/project files, namespaces, WPF classes, window title, executable paths, logs and documentation consistently. The workspace directory itself stays at its current location so the open workspace and attachments remain accessible. There is no Git repository initialized here and no remote publishing was requested.

## Progress

- [x] Inspected solution, source, scripts and ignore rules.
- [x] Renamed maintained files, all eight projects, namespaces and solution; updated README branding and commands.
- [x] Locked restore and Release build passed with zero warnings/errors; all 57 tests passed. Renamed app discovered Iriun, refreshed and closed cleanly.

## Decisions and recovery

Replace the old project identifier throughout maintained source and docs, while preserving third-party model filenames/licenses and ignored historical diagnostics. Rename project directories only after checking that resolved paths remain under the workspace. Regenerate bin/obj outputs to avoid stale WPF generated classes and old assembly metadata. These are disposable build artifacts. Do not move the parent workspace, initialize Git or publish to GitHub.

## Implementation and validation

Use Veylo.sln and Veylo.* project names, including Veylo.App, Veylo.Core, Veylo.AI, Veylo.Platform.Windows and the tests/tools. Update all project references and WPF x:Class declarations. The executable becomes Veylo.App.exe and new logs go to LocalAppData/Veylo/Logs. Set the product/window identity to Veylo and give the README a concise product introduction. Run locked restore, Release build, the existing 57 tests and the UI smoke script. Expect no missing references, stale namespaces or XAML loading errors.

## Discoveries

The workspace is not a Git repository. Existing ignore rules already exclude build outputs, model downloads and local diagnostic images.

## Outcomes

Veylo.sln and Veylo.App.exe are ready. The README introduces Veylo with “Your camera. Your scene.” Source/docs/scripts contain no remaining old project identifiers. Model assets/licenses and the parent workspace directory are preserved. GitHub publication remains the user's next action; suggested repository name: veylo.

Revision note: completed rename and verified references, XAML loading, automated tests and application lifecycle.
