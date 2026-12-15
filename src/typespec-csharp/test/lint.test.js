// The `olve` linter ruleset: compiles fixtures with it on (no emit) and checks what it reports.

import assert from "node:assert/strict";
import { dirname, join } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";
import { compile, NodeHost } from "@typespec/compiler";

const here = dirname(fileURLToPath(import.meta.url));

async function lint(fixture, linterRuleSet = { extends: ["@olivervea/typespec-csharp/olve"] }) {
  const program = await compile(NodeHost, join(here, "fixtures", `${fixture}.tsp`), { noEmit: true, linterRuleSet });
  return program.diagnostics.map((d) => ({
    severity: d.severity,
    code: d.code,
    message: d.message,
    target: d.target?.name,
  }));
}

const unpagedHint = `or say why it isn't paged with @unpaged("<reason>").`;

test("paged-lists warns on every GET that answers a bare list, and nothing else", async () => {
  const diagnostics = await lint("paged-lists");
  const rule = "@olivervea/typespec-csharp/paged-lists";
  assert.ok(diagnostics.every((d) => d.severity === "warning" && d.code === rule));
  assert.deepEqual(
    diagnostics.map((d) => `${d.target}: ${d.message}`).sort(),
    [
      `warnArray: GET operation 'warnArray' returns a list (Run[]) without paging. Mark it @paged and return Slice<Run>, ${unpagedHint}`,
      `warnBoard: GET operation 'warnBoard' returns 'Board', whose 'runs' is a bare list of Run. Page the list (@paged, Slice<Run>), ${unpagedHint}`,
      `warnBody: GET operation 'warnBody' returns a list (Run[]) without paging. Mark it @paged and return Slice<Run>, ${unpagedHint}`,
      `warnList: GET operation 'Runs.warnList' returns a list (Run[]) without paging. Mark it @paged and return Slice<Run>, ${unpagedHint}`,
      `warnNullableProperty: GET operation 'warnNullableProperty' returns 'NullableRuns', whose 'runs' is a bare list of LongRun. Page the list (@paged, Slice<LongRun>), ${unpagedHint}`,
      `warnScalarArray: GET operation 'warnScalarArray' returns a list (string[]) without paging. Mark it @paged and return Slice<string>, ${unpagedHint}`,
    ]
      .concat(
        // An operation declared from a template is checked like any other; the template and its instance are not.
        `all: GET operation 'CrudRuns.all' returns a list (Run[]) without paging. Mark it @paged and return Slice<Run>, ${unpagedHint}`,
        `runsFromTemplate: GET operation 'runsFromTemplate' returns a list (Run[]) without paging. Mark it @paged and return Slice<Run>, ${unpagedHint}`,
      )
      .sort(),
  );
});

test("paged-lists is off unless the olve ruleset (or the rule) is on", async () => {
  assert.deepEqual(await lint("paged-lists", {}), []);
  const byRule = await lint("paged-lists", { enable: { "@olivervea/typespec-csharp/paged-lists": true } });
  assert.equal(byRule.length, 8);
});

test("@unpaged misuse is an error", async () => {
  const diagnostics = await lint("unpaged-invalid");
  const lib = "error @olivervea/typespec-csharp";
  assert.deepEqual(diagnostics.map((d) => `${d.severity} ${d.code}: ${d.message}`).sort(), [
    `${lib}/paged-and-unpaged: An operation is @paged or @unpaged, not both.`,
    `${lib}/unpaged-reason: @unpaged needs a reason: say why the operation answers its whole list (e.g. "at most one per stage").`,
  ]);
});
