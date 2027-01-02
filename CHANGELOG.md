## v1.0.0 (2027-01-02)

### BREAKING CHANGE

- migrating to 1.0.0: move the project to .NET 11, replace Pagination/Page<T> with OffsetPagination/Slice<T>, replace Result<T>.Failure with Result.Failure<T>, and check callers of a [GenerateResult] MapToResult that match the generic grey-state message; Olve.AiRpg and Olve.VisualRegression, still on .NET 10, stay on 0.69 until they move
- [GenerateResult] MapToResult(allow{Case}: false) returns a grey case's ResultProblem or ResultProblemCollection payload, keeping its concrete type, instead of the generic "{Type} was {Case}." problem
- the obsolete static Result<T>.Failure(...) is removed; use Result.Failure<T>(...) or return the problems, which convert implicitly
- Pagination, Page<T>, the Paginate(Pagination) overloads, OffsetPagination.TryToPagination and Slice<T>.TryToPage are removed; use OffsetPagination and Slice<T> (new OffsetPagination(page * size, size) replaces new Pagination(page, size))
- every NuGet package targets net11.0 only (analyzers and source generators stay netstandard2.0); projects on .NET 10 stay on the 0.70.x releases until they move to .NET 11

### Feat

- **results**: remove Result<T>.Failure
- **paginations**: remove page-number pagination
- target .NET 11 only

### Fix

- **results**: MapToResult keeps a grey case's own problem


- release 1.0.0, leaving major version zero

## v0.70.0 (2026-12-30)

### Feat

- **olve-session**: add oh to OLVE_CLIS

## v0.69.0 (2026-12-16)

### BREAKING CHANGE

- ParameterProblem is removed; @paged and string-enum binding problems carry the tag parameter:<wire name>, and ParameterBindingException.Problem is a ResultProblem
- @paged no longer writes the x-olve-paged OpenAPI extension, and @typespec/openapi is no longer a peer dependency

### Feat

- **typespec**: parameter problems are ResultProblems tagged parameter:<name>
- **typespec**: @paged no longer marks x-olve-paged in OpenAPI

## v0.68.0 (2026-12-16)

### Feat

- **olve-session**: publish olve, the shared sign-in of the Olve CLIs, as @olivervea/olve-session

## v0.67.0 (2026-12-15)

### Feat

- **typespec-csharp**: paged-lists lint rule in the olve ruleset, and @unpaged

## v0.66.0 (2026-12-15)

### Feat

- **typespec**: @paged binds offset and limit itself, exposes its limits, marks x-olve-paged; pageAll for TS clients
- **paginations**: Slice<T>.Map maps items and keeps offset, limit and totalCount

## v0.65.1 (2026-12-15)

### Fix

- **typespec**: paged offset and limit problems name their parameter (ParameterProblem)

## v0.65.0 (2026-12-12)

### Feat

- **typespec-csharp**: @paged offset paging with Slice<T>
- **paginations**: Slice<T> serializes as items, offset, limit and totalCount only

## v0.64.0 (2026-12-08)

### Feat

- **typespec-csharp**: @emitTypes for types no operation reaches; TypeSpecContract Root

## v0.63.2 (2026-11-13)

### Fix

- **ci**: publish to NuGet with trusted publishing

## v0.63.1 (2026-11-13)

### Fix

- **paths**: Unix paths everywhere but Windows, so macOS and the browser get working paths

## v0.63.0 (2026-11-10)

### Feat

- **fuzzy**: Olve.Fuzzy, FluentFuzzy moved into Olve.Utilities

## v0.62.0 (2026-11-05)

### Feat

- **typespec**: @id types uuid scalars as Id<T>

## v0.61.0 (2026-10-30)

### Feat

- **typespec**: OTSP005 only when the app calls AddOperationHandlers
- **typespec**: AddOperationHandlers registers [OperationHandler] classes
- **typespec**: AddOperationHandlers also finds record class handlers
- **typespec**: TypeSpecContract MSBuild targets and the AddOperationHandlers source generator

## v0.60.0 (2026-10-28)

### Feat

- **typespec**: streamed file and text responses, response headers, catch-all paths, HEAD and raw request bodies

### Fix

- **typespec**: streams disposed when a header is refused; catch-all only as the last segment; safe Content-Disposition in the example

## v0.59.0 (2026-10-28)

### Feat

- **typespec**: the generated code builds and runs under Native AOT

## v0.58.0 (2026-10-28)

### Feat

- **typespec**: the discriminated-union example receives a Shape and switches on Circle/Square; GetShape looks up by id
- **typespec**: per-topic examples built by the snapshot test for the skill; SSE and id notes in the README; lint and format checks for the emitter package
- **typespec**: prefix defaults to the service namespace; unsupported shapes tested one by one; generated examples kept current in the skill and README
- **typespec**: Olve.TypeSpec runtime and the @olivervea/typespec-csharp emitter, with their conformance suite

### Fix

- **typespec**: conformance fixture script imports by file URL (Windows); README YAML block has no file-like comment

## v0.57.0 (2026-10-27)

### Feat

- **utilities**: deprecate Pagination and Page<T>; offset/limit is the pagination model

## v0.56.0 (2026-10-26)

### Feat

- **paths**: add IsWithin for lexical containment checks

### Fix

- **paths**: evaluate . and .. in the left path before appending a relative path
- **paths**: treat any . or .. segment as navigation, so appended strings can't escape the base

## v0.55.0 (2026-09-27)

### Feat

- **minimalapi**: answer 404 for NotFoundProblem failures

## v0.54.0 (2026-09-26)

### Feat

- **stores**: carry committed values in store events and hold views weakly

## v0.53.0 (2026-09-26)

### Feat

- **stores**: add EntityStoreColumns for dense per-entity values
- **stores**: add TryAdd to EntityStore

### Perf

- **stores**: add benchmarks for per-frame entity state

## v0.52.0 (2026-09-26)

### Feat

- **results**: add IsRetryable to problems

## v0.51.0 (2026-09-26)

### Feat

- **paginations**: add offset/limit pagination
- **results**: pick problems by type
- **stores**: add EntityStoreOrderedView

### Fix

- **stores**: keep indexes consistent under concurrent writes
- **stores**: shield event handlers from each other's exceptions
- **stores**: make entity store indexes disposable

### Refactor

- **paginations**: require explicit pagination bounds

## v0.50.0 (2026-09-21)

### Feat

- **stores**: support collection expressions and enumeration on EntityStore

## v0.49.0 (2026-09-21)

### Feat

- **stores**: add Count to IEntityStore and EntityStore
- **stores**: add IEntityStore, generic id, and ShortId<T>

## v0.48.0 (2026-07-01)

### Feat

- map grey cases via optional allow flags in generated MapToResult
- flag empty and non-static-partial [GenerateResult] factories (ORES003/ORES004)
- emit MapToResult() for grey-free [GenerateResult] types
- emit value equality for [GenerateResult] types
- emit ToString() for [GenerateResult] types
- flag multi-parameter [GenerateResult] case factories (ORES002)
- regenerate DeletionResult via [GenerateResult]
- emit implicit problem conversions and [MustBeUsedWhenReturned] for [GenerateResult]
- source-generate multi-state result types via [GenerateResult]

## v0.47.1 (2026-06-29)

### Fix

- don't flag awaited fluent assertions in MustBeUsedWhenReturned (ORES001)

## v0.47.0 (2026-06-29)

### BREAKING CHANGE

- Olve.Results.Analyzers now requires a Roslyn 5.3+ host
(.NET 10 SDK or matching Visual Studio); older SDKs skip the analyzer.

## v0.46.0 (2026-06-29)

### Feat

- promote EntityStore and Event into Olve.Utilities.Stores

## v0.45.0 (2026-06-28)

### Feat

- enforce result observation with MustBeUsedWhenReturned analyzer

### Fix

- strip NoBuild in analyzer pack target so dotnet pack --no-build works
- aggregate all problems in Result.Concat and OpenRaster parsers

## v0.44.0 (2026-04-17)

### BREAKING CHANGE

- PaginatedResult<T> removed. Use Page<T> instead.

### Feat

- replace PaginatedResult<T> with Page<T>

## v0.43.0 (2026-04-05)

### Feat

- add marketplace manifest for plugin distribution
- add olve-packages Claude Code plugin with API reference skills

## v0.42.0 (2026-03-29)

### Feat

- add AOT-compatible JSON serialization and IParsable to Id/Id<T>

## v0.41.0 (2026-03-28)

### Feat

- fetch NuGet API key from OpenBao via AppRole

## v0.40.0 (2026-03-28)

### Feat

- add TryEnqueue to FixedSizeQueue
- add back-pressure configuration to FixedSizeQueue (#56)
- add ExceptionSummary property to ResultProblem for JSON round-tripping
- add AOT/trimming support for Olve.Results and Olve.MinimalApi

### Fix

- use GITHUB_TOKEN instead of expired PAT in push workflow

## v0.39.1 (2026-03-14)

### Refactor

- remove TinyExr wrapper, expose bindings as public API

## v0.39.0 (2026-03-14)

### Feat

- add win-x64 TinyEXR build, remove native source from repo

## v0.38.0 (2026-02-19)

### Feat

- add temporary path creation to Olve.Paths (#53)

### Refactor

- replace OneOf returns with TryGet pattern in collections (#57)

## v0.37.2 (2026-02-18)

### Refactor

- replace Result returns with TryGet pattern in DirectedGraph

## v0.37.1 (2026-02-18)

### Fix

- add Olve.OpenRaster to NuGet publish matrix

## v0.37.0 (2026-02-17)

### Feat

- add implicit conversions from ResultProblem to DeletionResult
- add extension methods for Result, DeletionResult, Dictionary, and IPath

## v0.36.1 (2025-11-15)

### Fix

- upgrading dependency versions

## v0.36.0 (2025-11-15)

### Feat

- using dotnet 10

## v0.35.2 (2025-11-09)

### Fix

- remove extra '>' from inheritdoc tags in Result ToString methods

## v0.35.1 (2025-11-08)

### Fix

- removing creation from Id<T>

## v0.35.0 (2025-11-08)

### Feat

- redoing Ids to now be backed by Guid

## v0.34.0 (2025-10-04)

### Feat

- **Olve.Results**: moved Result<T>.Failure() to Result.Failure<T>()

## v0.33.0 (2025-09-13)

### Feat

- **Olve.Utilities**: added UnionId<T1, T2>

## v0.32.2 (2025-08-09)

### Fix

- **Olve.Utilities**: Added Parse method to Id<T>

## v0.32.1 (2025-08-09)

### Fix

- **Olve.Results**: overrode Result.ToString

## v0.32.0 (2025-08-08)

### Feat

- **Olve.Logging**: added logging project

## v0.31.0 (2025-08-05)

### Feat

- **Olve.Validation**: added new `WithMessage` and `WithProblem` methods for validators
- **Olve.Validation**: add enumerable validators

## v0.30.0 (2025-08-03)

### Feat

- added Olve.MinimalApi for minimal api extensions

## v0.29.1 (2025-08-03)

### Fix

- **Olve.Validation**: added `params` to MustBeOneOf
- **Olve.Validation**: renamed validation methods to be more human readable

## v0.29.0 (2025-08-03)

### Feat

- added support for non-Func result chaining

## v0.28.2 (2025-08-02)

### Fix

- fixed cicd

## v0.28.1 (2025-08-02)

### Fix

- reverting package versions

## v0.28.0 (2025-07-28)

### Feat

- add dagger build pipeline

## v0.27.0 (2025-07-27)

### Feat

- publish source generation analyzer
- add ValidatorFor source generator

### Fix

- correct default value validation
- improving ValidatorFor ergonomics
- renaming Olve.Results.Validation to Olve.Validation

## v0.26.2 (2025-07-21)

### Refactor

- remove copy properties generator

## v0.26.1 (2025-07-21)

### Fix

- use BuilderGenerator 3.0.5
- downgrade ask version requirement
- removed Olve.SG.CopyProperties generator and tests

## v0.26.0 (2025-07-21)

### Feat

- **docs**: add project READMEs to site

## v0.24.1 (2025-07-21)

### Fix

- align Roslyn packages with SDK

## v0.24.0 (2025-07-21)

### Feat

- add Olve.Results.Validation
- add BuilderGenerator package

## v0.23.0 (2025-07-05)

### Feat

- add FixedSizeQueue

## v0.22.2 (2025-06-07)

### Fix

- fixing broken nuget upload

## v0.22.1 (2025-06-07)

### Fix

- Add DeletionResult.Failed utility method

## v0.22.0 (2025-06-07)

### Feat

- add Result.Failed utility property

## v0.21.0 (2025-06-07)

### Feat

- Add support for TUnit assertions for Result and Result<T> from Olve.Results

### Fix

- Olve.Results.TUnit is no longer seen as a test project

## v0.20.2 (2025-05-13)

### Fix

- `GetCurrentDirectory` and `GetHomeDirectory` now return `IPath` as expected. Added `IPurePath` variants.
- path segments starting with '.' are no longer seen as relative paths automatically

## v0.20.1 (2025-04-22)

### Refactor

- PureUnixPath -> UnixPurePath
- making internal PureUnixPath ctor into a static method to fit PureWindowsPath

## v0.20.0 (2025-04-22)

### Feat

- adding support for windows in Olve.Paths

### Fix

- improving support on unsupported platforms

## v0.19.3 (2025-04-12)

### Fix

- force redeploy

## v0.19.2 (2025-04-12)

### Fix

- force redeploy

## v0.19.1 (2025-04-12)

### Fix

- bumped dependencies

## v0.19.0 (2025-04-12)

### Feat

- added directed graph and typed id classes

## v0.18.0 (2025-04-11)

### Feat

- using `Olve.Paths` in `Olve.Utilities`
- using `Olve.Paths` for `ProblemOriginInformation`

## v0.17.2 (2025-04-08)

### Fix

- setting workflow triggers

## v0.17.1 (2025-04-08)

### Fix

- bump

## v0.17.0 (2025-04-08)

### Feat

- globbing
- refactored purepath and path to be interfaces

### Fix

- actually builds

## v0.16.0 (2025-04-06)

### Feat

- adding Olve.Paths

## v0.15.0 (2025-03-27)

### Feat

- **Olve.Results**: added `Result.IfProblem`
- adding static configurable default values to `ResultProblem.Tags`, `ResultProblem.Severity` and `ResultProblem.Source`

## v0.14.0 (2025-03-19)

### Feat

- adding `Result.Chain` to `Result<T>` and renaming the previous operation `Result.Concat` for clarity

### Refactor

- fixing file name

## v0.13.0 (2025-03-18)

### Feat

- **Olve.Result**: allow chaining `Result` using the static `Result.Chain` method

## v0.12.1 (2025-03-18)

### Fix

- removing `RequiresPreviewFeature` attributes

## v0.12.0 (2025-03-18)

### Feat

- adding `Result.Try<TException>` and `Result.Try<TValue, TException>`

## v0.11.0 (2025-03-18)

### Feat

- added more brief `ResultProblemCollection.Prepend` shorthand

### Fix

- fixed broken ci/cp pipeline

## v0.10.1 (2025-03-14)

### Fix

- fixing incorrect `NotNullWhen` boolean value for `TryPickProblems`

## v0.10.0 (2025-03-14)

### Feat

- adding missing `IEnumerable<Result>.TryPickProblems` for non-generic `Result`

### Perf

- added `[NotNullWhen]`, lazy initialization and allowed nullable results to `problems` and `values` in `TryPickProblems`

## v0.9.0 (2025-03-08)

### Feat

- adding `DeletionResult` for deletion operations
- adding `Success` class

### Fix

- specifying `problems` parameter in `Result.Success` static methods

## v0.8.0 (2025-03-05)

### Feat

- adding `ResultProblem.ToDebugString` with tests
- adding stacktrace information in `ResultProblem.OriginInformation`

### Fix

- setting .net version in CI to equal 9.0.100
- setting .net version in CI to equal 9.0.100

## v0.7.1 (2025-02-03)

### Fix

- improving support for linux in `ProjectFolderHelper.cs`

## v0.7.0 (2025-02-01)

### Feat

- adding `PickRandom`  and `PickRandomOrDefault` extension methods to `IEnumerable<T>`

### Refactor

- renamed unused lambda argument to `_`

## v0.6.0 (2025-01-31)

### Feat

- adding `GetOrAdd` and `TryUpdate` `Dictionary` extension methods

## v0.5.1 (2025-01-30)

### Fix

- tagging `TryAsSet` and `TryAsReadOnlySet` output with `NotNullWhen(true)`

## v0.25.0 (2025-07-21)

### Feat

- **docs**: add project READMEs to site

## v0.24.1 (2025-07-21)

### Fix

- align Roslyn packages with SDK

## v0.24.0 (2025-07-21)

### Feat

- add Olve.Results.Validation
- add BuilderGenerator package

## v0.23.0 (2025-07-05)

### Feat

- add FixedSizeQueue

## v0.22.2 (2025-06-07)

### Fix

- fixing broken nuget upload

## v0.22.1 (2025-06-07)

### Fix

- Add DeletionResult.Failed utility method

## v0.22.0 (2025-06-07)

### Feat

- add Result.Failed utility property

## v0.21.0 (2025-06-07)

### Feat

- Add support for TUnit assertions for Result and Result<T> from Olve.Results

### Fix

- Olve.Results.TUnit is no longer seen as a test project

## v0.20.2 (2025-05-13)

### Fix

- `GetCurrentDirectory` and `GetHomeDirectory` now return `IPath` as expected. Added `IPurePath` variants.
- path segments starting with '.' are no longer seen as relative paths automatically

## v0.20.1 (2025-04-22)

### Fix

- improving support on unsupported platforms

### Refactor

- PureUnixPath -> UnixPurePath
- making internal PureUnixPath ctor into a static method to fit PureWindowsPath

## v0.20.0 (2025-04-22)

### Feat

- adding support for windows in Olve.Paths

## v0.19.3 (2025-04-12)

### Fix

- force redeploy

## v0.19.2 (2025-04-12)

### Fix

- force redeploy

## v0.19.1 (2025-04-12)

### Fix

- bumped dependencies

## v0.19.0 (2025-04-12)

### Feat

- added directed graph and typed id classes

## v0.18.0 (2025-04-11)

### Feat

- using `Olve.Paths` in `Olve.Utilities`
- using `Olve.Paths` for `ProblemOriginInformation`

## v0.17.0 (2025-04-08)

### Feat

- globbing
- refactored purepath and path to be interfaces

## v0.16.0 (2025-04-06)

### Feat

- adding Olve.Paths

## v0.15.0 (2025-03-27)

### Feat

- **Olve.Results**: added `Result.IfProblem`
- adding static configurable default values to `ResultProblem.Tags`, `ResultProblem.Severity` and `ResultProblem.Source`

## v0.14.0 (2025-03-19)

### Feat

- adding `Result.Chain` to `Result<T>` and renaming the previous operation `Result.Concat` for clarity

### Refactor

- fixing file name

## v0.13.0 (2025-03-18)

### Feat

- **Olve.Result**: allow chaining `Result` using the static `Result.Chain` method

## v0.12.1 (2025-03-18)

### Fix

- removing `RequiresPreviewFeature` attributes

## v0.12.0 (2025-03-18)

### Feat

- adding `Result.Try<TException>` and `Result.Try<TValue, TException>`

## v0.11.0 (2025-03-18)

### Feat

- added more brief `ResultProblemCollection.Prepend` shorthand

### Fix

- fixed broken ci/cp pipeline

## v0.10.1 (2025-03-14)

### Fix

- fixing incorrect `NotNullWhen` boolean value for `TryPickProblems`

## v0.10.0 (2025-03-14)

### Feat

- adding missing `IEnumerable<Result>.TryPickProblems` for non-generic `Result`

### Perf

- added `[NotNullWhen]`, lazy initialization and allowed nullable results to `problems` and `values` in `TryPickProblems`

## v0.9.0 (2025-03-08)

### Feat

- adding `DeletionResult` for deletion operations
- adding `Success` class

### Fix

- specifying `problems` parameter in `Result.Success` static methods

## v0.8.0 (2025-03-05)

### Feat

- adding `ResultProblem.ToDebugString` with tests
- adding stacktrace information in `ResultProblem.OriginInformation`

### Fix

- setting .net version in CI to equal 9.0.100
- setting .net version in CI to equal 9.0.100

## v0.7.1 (2025-02-03)

### Fix

- improving support for linux in `ProjectFolderHelper.cs`

## v0.7.0 (2025-02-01)

### Feat

- adding `PickRandom`  and `PickRandomOrDefault` extension methods to `IEnumerable<T>`

### Refactor

- renamed unused lambda argument to `_`

## v0.6.0 (2025-01-31)

### Feat

- adding `GetOrAdd` and `TryUpdate` `Dictionary` extension methods

## v0.5.1 (2025-01-30)

### Fix

- tagging `TryAsSet` and `TryAsReadOnlySet` output with `NotNullWhen(true)`

## v0.5.0 (2025-01-30)

### BREAKING CHANGE

- name of arguments of types implementing `IOperation` or `IAsyncOperation` should be changed from `input` to `request`

### Fix

- `IOperation` and `IAsyncOperation` uses `TRequest request` instead of `TInput input` as argument

## v0.4.0 (2025-01-29)

### Feat

- adding `OneToManyLookup`

### Fix

- adding `Meziantou.Analyzer` and rectifying issues

## v0.3.0 (2025-01-29)

### Feat

- adding `TryAsSet<T>` and `TryAsReadOnlySet<T>` on `IEnumerable<T>`

## v0.2.0 (2025-01-17)

### Feat

- added `Assert.IsEmpty(IEnumerable<T>)` and `Assert.IsNotEmpty(IEnumerable<T>)`

## v0.1.2 (2025-01-17)

### Fix

- release moved to same action as bump to keep new changelog

## v0.1.1 (2025-01-17)

### Fix

- making release step not require git ref tag

## v0.1.0 (2025-01-17)

### Feat

- added extension method ToResultFunc to map this Action<T> to Func<T, Result>
