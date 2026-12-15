/** One slice of a paged list, as a `@paged` operation answers it. */
export interface Slice<T> {
  items: T[];
  offset: number;
  limit: number;
  totalCount: number;
}

/** The page `pageAll` asks for: pass it as the operation's query (`{ query: { ...page } }`). */
export interface PageRequest {
  offset: number;
  /** Set only when `pageAll`'s `limit` option is. */
  limit?: number;
}

/** What `fetchPage` answers: the slice, or a Hey API result holding it (its `error` is thrown). */
export type PageResult<T> = Slice<T> | { data?: Slice<T> | undefined; error?: unknown };

export interface PageAllOptions<T> {
  /** The page size to ask for; the operation's default when left out. */
  limit?: number;
  /** An item's identity, for items without an `id` (`@paged(#{ noId: true })`). */
  key?: (item: T) => unknown;
}

/**
 * Yields every item of a paged list, page after page, dropping an item whose id it has already yielded (items shift
 * between pages when the list changes while it is read).
 *
 * @example
 * ```ts
 * for await (const run of pageAll((page) => listRuns({ query: { ...page, status: "failed" } }))) console.log(run.id);
 * ```
 */
export function pageAll<T>(
  fetchPage: (page: PageRequest) => Promise<PageResult<T>>,
  options: PageAllOptions<T> & { key: (item: T) => unknown },
): AsyncGenerator<T, void, undefined>;
/**
 * Yields every item of a paged list whose items have an `id`, page after page, dropping an item whose id it has already yielded (items shift
 * between pages when the list changes while it is read).
 *
 * @example
 * ```ts
 * for await (const run of pageAll((page) => listRuns({ query: { ...page, status: "failed" } }))) console.log(run.id);
 * ```
 */
export function pageAll<T extends { id: unknown }>(
  fetchPage: (page: PageRequest) => Promise<PageResult<T>>,
  options?: PageAllOptions<T>,
): AsyncGenerator<T, void, undefined>;
