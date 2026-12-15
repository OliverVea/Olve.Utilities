// Type checks of src/paging.d.ts (npm run typecheck): how a Hey API client's function fits pageAll.
import { pageAll, type Slice } from "@olivervea/typespec-csharp/paging";

interface Run {
  id: string;
  status: "ok" | "failed";
}
interface Note {
  text: string;
}

// The shape of a Hey API SDK function's result (RequestResult), without and with throwOnError.
declare function listRuns(options: {
  query?: { offset?: number; limit?: number; status?: "ok" | "failed" };
}): Promise<
  ({ data: Slice<Run>; error: undefined } | { data: undefined; error: { code: string } }) & { response: Response }
>;
declare function listRunsOrThrow(options: { query?: { offset?: number; limit?: number } }): Promise<{
  data: Slice<Run>;
  response: Response;
}>;
declare function listNotes(options: { query?: { offset?: number; limit?: number } }): Promise<{ data: Slice<Note> }>;

export async function examples(): Promise<string[]> {
  const out: string[] = [];
  for await (const run of pageAll((page) => listRuns({ query: { ...page, status: "failed" } }))) out.push(run.status);
  for await (const run of pageAll((page) => listRunsOrThrow({ query: page }), { limit: 100 })) out.push(run.id);
  for await (const note of pageAll((page) => listNotes({ query: page }), { key: (n) => n.text })) out.push(note.text);
  // @ts-expect-error items without an id need a key
  pageAll((page) => listNotes({ query: page }));
  return out;
}
