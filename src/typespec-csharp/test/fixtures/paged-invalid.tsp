// @paged misuse: each operation named `bad…` is one error; the others compile (see ../emitter.test.js).
import "@typespec/http";
import "@olivervea/typespec-csharp";

using Http;
using Olve.CSharp;

@service
namespace PagedInvalid;

model Run {
  id: string;
}

/** Its id comes from its base model. */
model LongRun extends Run {}

model Note {
  text: string;
}

@paged @get @route("arrays") op badReturnType(): Run[];
@paged @get @route("notes") op badNoId(): Slice<Note>;
@paged(#{ defaultLimit: 50, maxLimit: 10 }) @get @route("limits") op badLimits(): Slice<Run>;
@paged(#{ defaultLimit: 0 }) @get @route("zero") op badZeroLimit(): Slice<Run>;
@paged @get @route("own") op badOwnLimit(@query limit?: int32): Slice<Run>;

@paged(#{ noId: true }) @get @route("ok-notes") op notes(): Slice<Note>;
@paged @get @route("long-runs") op longRuns(): Slice<LongRun> | NotFoundResponse;
@route("again") op again is longRuns;
