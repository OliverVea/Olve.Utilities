// The paged-lists lint rule: each operation named `warn…` gets one warning; the others are fine (see ../lint.test.js).
import "@typespec/http";
import "@olivervea/typespec-csharp";

using Http;
using Olve.CSharp;

@service
namespace PagedLists;

model Run {
  id: string;
}

model LongRun extends Run {}

/** A value without an id: not a resource. */
model Label {
  text: string;
}

model Board {
  name: string;
  runs: Run[];
}

model Detail {
  id: string;
  tags: string[];
  labels: Label[];
}

model NullableRuns {
  runs: LongRun[] | null;
}

@get @route("runs") op warnArray(): Run[];
@get @route("names") op warnScalarArray(): string[];
@get @route("board") op warnBoard(): Board | NotFoundResponse;
@get @route("nullable") op warnNullableProperty(): NullableRuns;
@get @route("body") op warnBody(): {
  @statusCode _: 200;
  @body body: Run[];
};

@route("/api/runs")
interface Runs {
  @get warnList(): Run[];
}

@paged @get @route("paged") op pagedRuns(): Slice<Run>;
@unpaged("At most one per stage.") @get @route("stages") op unpagedRuns(): Run[];
@get @route("detail") op detail(): Detail;
@get @route("run") op one(): Run | NotFoundResponse;
@post @route("runs") op create(): Run[];
@get @route("errors") op errorList(): Run | {
  @statusCode _: 400;
  @body problems: Run[];
};

op listOf<T>(): T[];
@get @route("template") op runsFromTemplate is listOf<Run>;

interface Crud<T> {
  @get @route("crud") all(): T[];
}
@route("/api/crud") interface CrudRuns extends Crud<Run> {}
