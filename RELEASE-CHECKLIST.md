# Release checklist

## Version 10.8.0 explicit collection results

1. Check the five intentional removals and the public generic replacements. Confirm that the analyzer runs in a clean C# consumer and carries no runtime dependencies.
2. Run locked restore, Release build, formatting, headers, test selection, all unit tests and the five remaining independent validations.
3. Validate the local package, symbols and ownership notices. Check the release commit on GitHub and permit only the exact additional tag v10.8.0 in the NuGet environment.
4. Verify publication, signatures and a fresh registry install. Mark the release as breaking for existing callers.

## Version 10.7.0 indexing improvements

1. Check headers, locked restore, formatting, Release build, test selection,
   the full test suite and all seven benchmark validators. Verify the public
   API, dependency lock files and License 2.5 against 10.6.0.
2. Repeat the [comparison workloads](PRODUCTION-BENCHMARKS.md) on one
   machine. Check actual match counts, the allocation and retained-memory
   columns, and the distinction between visitors and enumerators.
3. Confirm the packaged README, guides, license, author, commit and portable
   symbols match the release. Test a clean local consumer.
4. Require successful CI on the release commit and allow the exact tag
   `v10.7.0` in the protected `nuget` environment. Publish the GitHub release,
   then verify the signed package, symbols and a fresh NuGet.org install.

## Version 10.6.0 source-available license 2.5

1. Compare the approved section 4A with the package text. Verify the
   landing page, listings and qualifying product examples. Check that
   sections 1 through 4 and 4B through 9 keep their 10.5.0 wording.
2. Check copyright headers and formatting, restore locked dependencies,
   build in Release and run every test and validator. Compare the API
   with 1.2.0. Check the package license, authorship, acceptance, README,
   guide, release notes, commit, matching symbols and clean installation.
3. Allow the exact tag `v10.6.0` in the protected `nuget` environment.
   Verify CI before publishing the GitHub release. Verify the NuGet.org
   signature, package text and symbols, then install from an empty cache.

## Version 10.5.0 source-available license 2.4

1. Verify the section 3A restriction on compiled binaries, its mandatory
   rights exception and continued permissions for source code. Compare
   all other license terms with 10.4.0.
2. Check headers and formatting, restore locked dependencies, build in
   Release, run all tests and benchmark validators and compare the API
   with 1.2.0. Check the package license, README, release notes, author,
   commit, symbols, license acceptance and clean installation.
3. Allow the exact tag `v10.5.0` in the protected `nuget` environment.
   Verify CI before publishing the GitHub release. Check the signature,
   package contents, symbols and installation from NuGet.org.

## Version 10.4.0 source-available license 2.3

1. Check all C# copyright headers with `./eng/Test-CopyrightHeaders.ps1`.
   Restore locked dependencies, verify formatting, build in Release, run
   all tests and benchmark validators and compare the API with 1.2.0.
2. Verify both section 4A credit options, the full credit in written
   documentation and the unchanged limits on section 4B exemptions.
   Check the package's license acceptance, authorship, links, symbols,
   commit and installation in a clean project.
3. Allow the exact tag `v10.4.0` in the protected `nuget` environment.
   Verify CI on the release commit before publishing the GitHub release.
4. Check the public signature, license, symbols and commit. Install and
   run the consumer test from NuGet.org with an empty cache.

## Version 10.3.0 source-available license 2.2

1. Restore locked dependencies, check formatting, build in Release, run
   all tests and benchmark validators, and check API compatibility with 1.2.0.
2. Compare the license with 10.2.0. Check section 4A's version and
   cross-reference, section 4B's limits and the product-page example.
   Verify Ernie Gunning's attribution, license acceptance, packaged
   documentation, release notes, symbols and commit. Test a clean install.
3. Allow the exact tag `v10.3.0` in the protected `nuget` environment.
   Verify CI on the release commit before publishing the GitHub release.
4. Verify the public package signature, license, symbols and commit.
   Repeat the clean consumer test against NuGet.org.

## Version 10.2.0 source-available license 2.1

1. Restore locked dependencies, build in Release, run the test suite and
   benchmark validators, then check API compatibility against 1.2.0.
2. Check that the license and package metadata identify Ernie Gunning.
   Compare sections 1 through 9 with 10.1.0 except for the new section 4A.
   Verify that the README links to the original project and that the package
   includes the public credit examples in `docs/attribution.md`. Check the
   license and risk notices before the installation commands.
   Verify that the NuGet manifest requests license acceptance and points
   to `LICENSE.txt`. Compare both the license and README to the release
   revision and install the package in a clean .NET 10 project.
3. Allow the exact release tag `v10.2.0` in the protected `nuget`
   environment. Verify CI on the release commit before publishing the
   GitHub release. Follow the trusted publishing workflow below.
4. Check the license, symbols and package signature on NuGet.org and
   repeat the clean consumer test against the public feed.

## Version 1.2.0 adaptive compaction

- [x] Restore with `dotnet restore RadixForge.sln --locked-mode` and run the
  Release build, formatting checks and all 203 tests.
- [x] Run the six benchmark validators, including the range adapters.
- [x] Check the package API against the published 1.1.0 baseline.
- [x] Build the .NET 10 package and portable symbols.
- [x] Install from a local feed with an empty cache and test synchronous
  and asynchronous compaction, removal, exact, prefix and range lookups.
- [x] Check the revision in both manifests and match portable symbols to
  the assembly. Test the release checks with altered identities and digests.
- [x] Configure the [`nuget` environment](https://github.com/ToolMaker/RadixForge/settings/environments)
  before release. The deployment policy at the time allowed only `v1.2.0`.
  Review tag creation and workflow edits before each release.
- [x] Check `NUGET_USER` and the NuGet.org trusted publishing policy for
  `ToolMaker/RadixForge`, workflow `publish-nuget.yml`, environment `nuget`.
  Confirm the owner can publish RadixForge and its symbols.
- [x] Merge the reviewed revision into `main` and verify CI.
- [x] Publish GitHub release `v1.2.0` to trigger trusted NuGet publishing.
- [x] Verify package and symbols on NuGet.org and repeat the consumer
  check using the public 1.2.0 package.

[GitHub Actions](https://github.com/ToolMaker/RadixForge/actions/runs/50794742680)
published [RadixForge 1.2.0](https://www.nuget.org/packages/RadixForge/1.2.0)
from [`d25ce78`](https://github.com/ToolMaker/RadixForge/commit/d25ce78da5d877c82cfaa72a8d2a61604686c510).
Two clean .NET 10 consumers installed and tested the package, one with
the exact version and one with the latest stable version. The repository
signature verified. All 20 packaged files and the debugger symbols matched
the release artifacts byte for byte.

### Release workflow

1. The reusable CI workflow validates the complete solution at the release
   revision, including every unit test, all six benchmark validators and the
   substring reference comparison. During release runs it skips
   packaging.
2. On a separate runner, `pack` checks the deployment environment and builds
   only `RadixForge/RadixForge.csproj` with locked dependencies. It checks
   the tag, revision, symbols and clean installation. Both SHA-256 hashes
   must match before and after validation.
3. After environment checks, `publish` downloads the exact artifact by ID,
   verifies its two file names and both hashes, then requests a short-lived
   NuGet key. This is the only job with `id-token: write`. It runs without
   a checkout or rebuild. Keep both files together for symbol publication.

If a dependency changes, regenerate the affected lock files with
`dotnet restore RadixForge.sln --force-evaluate`, review the resolved versions
and content hashes, then repeat the locked restore. Review action updates
and pin each external action to a full commit hash.

## Version 1.1.0 adaptive substring index

- [x] Add the generic production `AdaptiveGramIndex<TItem>` API.
- [x] Preserve exact ordinal UTF-16 semantics with runtime candidate verification.
- [x] Add adaptive sparse/bitmap postings and broad-query scan fallback.
- [x] Add mutable overlays, tombstones, automatic compaction, and explicit compaction.
- [x] Add result limits, cancellation, visitors, and concurrent access.
- [x] Add randomized, Unicode, mutation, capacity, disposal, and concurrency tests.
- [x] Add a production benchmark matrix and independent benchmark validator.
- [x] Add the validator to CI and NuGet publication gates.
- [x] Update XML docs, package metadata, README, guides, and changelog.
- [x] Pack and validate `RadixForge.1.1.0` from a clean consumer.
- [x] Merge the feature into `main`.
- [x] Publish GitHub release/tag `v1.1.0` to trigger trusted NuGet publishing.
- [x] Install `RadixForge 1.1.0` from NuGet.org and run the consumer smoke test.

## Historical first-release gate

The following checklist records the original MIT preview. For current
release instructions, see the versioned checklist above.

### Engineering gate

- [x] Target .NET 10.
- [x] Validate ordinal and ordinal-ignore-case semantics.
- [x] Productionize the path-compressed Node4/16/48/256 adaptive byte core.
- [x] Add the generic radix API, codec contract, standard string/integer
  codecs, byte-prefix overloads, and visitor APIs.
- [x] Remove the obsolete string-only compatibility façade before the first
  public release.
- [x] Remove recursive compaction.
- [x] Bound buffered tombstone retention by default.
- [x] Provide direct and buffered mutation policies.
- [x] Make disposal idempotent.
- [x] Track the public API with analyzers.
- [x] Generate XML documentation and symbol packages.
- [x] Mark the working package as `0.1.0-preview.1`.
- [x] Record final same-machine competitive benchmarks.
- [x] Inspect the final `.nupkg` and `.snupkg` contents.
- [x] Inspect the renamed RadixForge `.nupkg` and `.snupkg`, including the
  packaged README, documentation set, .NET 10 assembly, XML docs, and symbols.
- [x] Re-inspect those packages after the final repository and license metadata
  are applied.
- [x] Install the locally built RadixForge package into a clean .NET 10
  console app and run string, integer, prefix, visitor, ignore-case, removal,
  buffered-compaction, and disposal smoke checks.
- [x] Apply RadixForge to the package, assembly, namespace, solution, projects,
  tests, benchmarks, commands, and documentation.
- [x] Add and package the audience-oriented Markdown documentation set.

### Owner decisions required before publishing

- [x] Create or choose the public GitHub repository.
- [x] Choose the MIT license and add the matching `LICENSE` file/package
  metadata.
- [x] Add the real repository and project URLs to the package metadata.

Ernie Gunning is the current package author and copyright holder.

### Publication

- [x] Add repository CI for the Release build, tests, pack, and package
  validation.
- [x] Add release-only NuGet.org trusted-publishing automation.
- [ ] Push the public repository and create a preview tag/release.
- [ ] Publish the preview package and symbols to NuGet.org.
- [ ] Install the uploaded package into a clean sample application and run an
  exact/prefix smoke test.
