# Public Preview Release Checklist

## Engineering gate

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
- [ ] Re-inspect those packages after the final repository and license metadata
  are applied.
- [x] Install the locally built RadixForge package into a clean .NET 10
  console app and run string, integer, prefix, visitor, ignore-case, removal,
  buffered-compaction, and disposal smoke checks.
- [x] Apply RadixForge to the package, assembly, namespace, solution, projects,
  tests, benchmarks, commands, and documentation.
- [x] Add and package the audience-oriented Markdown documentation set.

## Owner decisions required before publishing

- [x] Create or choose the public GitHub repository.
- [ ] Choose a license and add the matching `LICENSE` file/package metadata.
- [x] Add the real repository and project URLs to the package metadata.

The license is intentionally not guessed in the project file. The package
author is currently `AgileCoding`. Until a license is chosen, the local
artifact is suitable for validation, not publishing.

## Publication

- [x] Add repository CI for the Release build, tests, pack, and package
  validation.
- [ ] Push the public repository and create a preview tag/release.
- [ ] Publish the preview package and symbols to NuGet.org.
- [ ] Install the uploaded package into a clean sample application and run an
  exact/prefix smoke test.
