# Result\<T\>

https://olivervea.github.io/Olve.Utilities/api/Olve.Results.Result-1.html

Readonly struct. Success with a value or failure. Implements `IResultType`. Marked `[MustBeUsedWhenReturned]` (ORES001).

Properties:
- `bool Succeeded`
- `bool Failed`
- `T? Value`
- `ResultProblemCollection? Problems`
- `bool IsRetryable` — `true` if failed and every problem is retryable; `false` on success

Static methods:
- `Result<T> Success(T value)` — prefer `Result.Success(value)` or implicit conversion
- No `Failure` here (removed in 1.0.0): use `Result.Failure<T>(...)` or return the problems

Instance methods:
- `bool TryPickProblems(out ResultProblemCollection? problems)` — true if failed
- `bool TryPickProblems(out ResultProblemCollection? problems, out T? value)` — true if failed; always populates both
- `bool TryPickProblem<TProblem>(out TProblem? problem) where TProblem : ResultProblem` — first problem assignable to `TProblem`; false on success
- `IEnumerable<TProblem> PickProblems<TProblem>() where TProblem : ResultProblem` — all matching problems; empty on success
- `bool TryPickValue(out T? value)` — true if succeeded
- `bool TryPickValue(out T? value, out ResultProblemCollection? problems)` — true if succeeded; always populates both
- `T GetValueOrDefault(T defaultValue)`
- `bool TryGetValueOrDefault(out T? value, T defaultValue)`
- `Result<T> IfProblem(Action<ResultProblemCollection> action)` — execute on failure, returns self
- `string ToString()` — returns "Success({value})" or "Failure"

Implicit conversions: `T` -> `Result<T>`, `ResultProblem` -> `Result<T>`, `ResultProblemCollection` -> `Result<T>`

Extension methods:
- `Result<TDest> Map<TDest>(Func<T, TDest> map)` — transform value. Returns original problems on failure.
- `Result<TDest> Bind<TDest>(Func<T, Result<TDest>> bind)` — transform with Result-returning func. Returns original problems on failure.
- `Result ToEmptyResult()` — discard value, keep success/failure.
- `Result<T> WithValueOnSuccess<T>(this Result result, T value)` — attach value to a successful valueless Result.
