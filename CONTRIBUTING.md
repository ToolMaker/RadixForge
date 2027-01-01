# Testing RadixForge

Use PowerShell 7.4 or later, Git and the .NET 10 SDK. For routine work, start
at the repository root with a focused run.

```powershell
./eng/Test-Changed.ps1             # Run the affected unit tests
./eng/Test-Changed.ps1 -List       # Preview the selected methods
./eng/Test-Changed.ps1 -Watch      # Also retest after saves until Ctrl+C
./eng/Test-Changed.ps1 -Base main  # Include local commits relative to main
./eng/Test-Changed.ps1 -Paths RadixForge/RadixKeyRange.cs
```

By default the runner compares tracked files against HEAD, including staged
and unstaged changes, and adds untracked files. A rename counts both paths.
Watch mode starts with that set and then considers only the files saved
together. It queues saves while tests are running. Restart watch mode when
switching branches. A failed run prints a short log and a nonzero exit code
for a single run. Watch mode reports the failure and keeps listening.

## How selection works

| Edit | What runs |
| --- | --- |
| One test method body | That method with every data row |
| Test fixture or helper in a test class | All test methods in that file |
| Ordered range query | Range tests and the shared range regressions |
| Case folding | Case-insensitive string and codec tests |
| Background compaction | Background tests and callers that exercise asynchronous compaction |
| General radix or substring implementation | The owning family and dependent cases |
| Shared build files or test assembly settings | A short set of checks across both index families |
| Documentation or benchmarks alone | No library unit tests |

The runner uses Roslyn to narrow supported method-only edits. Changes to
signatures, fields, shared helpers, multiple areas or unrecognized methods
keep the tests of each owning area. Explicit `-Paths` requests use file-level
selection. Run `./eng/Test-Selection.ps1` after changing the mapping in
[eng/TestAreas.psd1](eng/TestAreas.psd1). Register new source files there.
The inventory check catches missing files, stale patterns and test methods
that no library area selects. Local runs check the executed methods against
the plan. A filter matching no tests fails.

These rules describe expected dependencies. They cannot prove that an edit
has no other effects. Use a manual package build for wider verification.
A plain `dotnet test` still requests every discovered test.

## C# copyright headers

Start every new C# source file with the six comment lines from
[the header check](eng/Test-CopyrightHeaders.ps1), followed by a blank line.
Run `./eng/Test-CopyrightHeaders.ps1` to check the library, tests and
benchmarks. The check includes untracked, non-ignored C# files locally
and runs before the build in CI.

## CI and releases

Pull requests and pushes to main check formatting, build the solution, check
the mapping and run affected unit tests. A manual CI dispatch validates a
complete package without publishing. A matching GitHub release runs every
test in the solution without a filter, all four adapter and benchmark validators
and a deterministic substring comparison with a direct ordinal scan. It then
packages the library separately and verifies a clean consumer before publishing.

The reference comparison exercises existence, counts, snapshots and visits
with multiple limits, before and after edits and both forms of compaction.
Its API comparison count is separate from the MSTest case count. To reproduce
that comparison while preparing a package, run the following command.

```powershell
dotnet run -c Release --project RadixForge.Benchmarks -- --validate-substring-reference
```

See [the release checklist](RELEASE-CHECKLIST.md) for dependency locks, release
identity, package validation and deployment settings.
