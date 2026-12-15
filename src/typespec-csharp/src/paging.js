// pageAll: reads every item of a `@paged` operation, page after page, for TypeScript and JavaScript clients (Hey API
// or any other). Offset paging over a list that changes while it is read shifts items between pages: an item added
// before the current offset pushes the next page's first items back into view, so they come again. pageAll drops an
// item whose id it has already yielded. (An item removed before the current offset pulls one item past the next page's
// start, and that one is missed; offset paging can't avoid this. Read again, or page a list that only grows at its end.
// A list that gains a page or more at its head between every two fetches is never read to its end: break when done.)

/**
 * Yields every item of a paged list, fetching page after page from offset 0 until a page comes back empty or the
 * offset reaches the list's `totalCount` (read again from every page, so a list that grows is read to its new end).
 * An item whose id was already yielded is dropped.
 *
 * @template T
 * @param {(page: { offset: number, limit?: number }) => Promise<unknown>} fetchPage Fetches one page: answers the
 *   slice `{ items, offset, limit, totalCount }`, or a Hey API result `{ data, error }` holding it (an `error` is
 *   thrown).
 * @param {{ limit?: number, key?: (item: T) => unknown }} [options] `limit`: the page size to ask for (else the
 *   operation's default). `key`: an item's identity, for items without an `id` (`@paged(#{ noId: true })`).
 * @returns {AsyncGenerator<T, void, undefined>}
 */
export async function* pageAll(fetchPage, options = {}) {
  const key = options.key ?? ((item) => item?.id);
  const seen = new Set();
  let offset = 0;
  for (;;) {
    const page = options.limit === undefined ? { offset } : { offset, limit: options.limit };
    const slice = unwrap(await fetchPage(page));
    for (const item of slice.items) {
      const id = key(item);
      if (id === undefined || id === null)
        throw new TypeError("pageAll: an item has no id; pass `key` to say what identifies an item.");
      if (seen.has(id)) continue;
      seen.add(id);
      yield item;
    }
    if (slice.items.length === 0) return;
    offset = slice.offset + slice.items.length;
    if (offset >= slice.totalCount) return;
  }
}

/** The slice in what `fetchPage` answered: the slice itself, or a Hey API result's `data`. */
function unwrap(result) {
  if (isSlice(result)) return result;
  if (result && typeof result === "object" && "data" in result) {
    if (isSlice(result.data)) return result.data;
    if (result.error !== undefined) {
      if (result.error instanceof Error) throw result.error;
      throw new Error("pageAll: fetching a page failed.", { cause: result.error });
    }
  }
  throw new TypeError(
    "pageAll: fetchPage must answer a slice { items, offset, limit, totalCount } or { data: slice }.",
  );
}

const isSlice = (value) =>
  !!value && Array.isArray(value.items) && Number.isInteger(value.offset) && Number.isInteger(value.totalCount);
