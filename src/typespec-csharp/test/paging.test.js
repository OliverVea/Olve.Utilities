// pageAll (src/paging.js): reads a paged list page after page and drops items it has already yielded, including when
// the list changes between pages.

import assert from "node:assert/strict";
import { test } from "node:test";
import { pageAll } from "@olivervea/typespec-csharp/paging";

/** A server over `list` (read at each call, so a test can change it between pages), with a default limit. */
function server(list, { defaultLimit = 2 } = {}) {
  const requests = [];
  const fetchPage = async ({ offset, limit = defaultLimit }) => {
    requests.push({ offset, limit });
    return { items: list.slice(offset, offset + limit), offset, limit, totalCount: list.length };
  };
  return { fetchPage, requests };
}

const item = (id) => ({ id: `w${id}` });
const ids = (items) => items.map((i) => i.id).join(",");

async function collect(iterable, between = () => {}) {
  const out = [];
  for await (const x of iterable) {
    out.push(x);
    between(out.length);
  }
  return out;
}

test("reads every page in order, from offset 0, until the offset reaches totalCount", async () => {
  const { fetchPage, requests } = server([1, 2, 3, 4, 5].map(item));

  const items = await collect(pageAll(fetchPage));

  assert.equal(ids(items), "w1,w2,w3,w4,w5");
  assert.deepEqual(
    requests.map((r) => r.offset),
    [0, 2, 4],
  );
});

test("asks for the limit option on every page, or leaves it to the operation's default", async () => {
  const { fetchPage, requests } = server([1, 2, 3].map(item));
  const asked = [];

  await collect(pageAll((page) => (asked.push(page), fetchPage(page)), { limit: 3 }));
  await collect(pageAll((page) => (asked.push(page), fetchPage(page))));

  assert.deepEqual(asked[0], { offset: 0, limit: 3 });
  assert.equal(requests.length, 3);
  assert.deepEqual(asked[1], { offset: 0 });
});

test("an empty list is one request and no items", async () => {
  const { fetchPage, requests } = server([]);

  assert.deepEqual(await collect(pageAll(fetchPage)), []);
  assert.equal(requests.length, 1);
});

test("an item added at the head between pages pushes one back into the next page; it is yielded once", async () => {
  // Newest first: a new item goes in front, so everything shifts one place towards the end.
  const list = [5, 4, 3, 2, 1].map(item);
  const { fetchPage } = server(list);

  const items = await collect(pageAll(fetchPage), (n) => {
    if (n === 2) list.unshift(item(6)); // after the first page (w5, w4)
  });

  // The second page is w4 (again), w3: w4 is dropped, and the list is read to its new end.
  assert.equal(ids(items), "w5,w4,w3,w2,w1");
});

test("items added at the head on every page are dropped each time, and nothing is missed", async () => {
  const list = [6, 5, 4, 3, 2, 1].map(item);
  const { fetchPage } = server(list, { defaultLimit: 3 });
  let next = 7;

  const items = await collect(pageAll(fetchPage), (n) => {
    if (n % 3 === 0) list.unshift(item(next++), item(next++)); // two new items after every full page
  });

  assert.equal(ids(items), "w6,w5,w4,w3,w2,w1");
});

test("an item added at the end while reading is read too (totalCount is read again on every page)", async () => {
  const list = [1, 2, 3].map(item);
  const { fetchPage } = server(list);

  const items = await collect(pageAll(fetchPage), (n) => {
    if (n === 2) list.push(item(4));
  });

  assert.equal(ids(items), "w1,w2,w3,w4");
});

test("an item removed before the offset pulls the next page's first item back: offset paging misses it", async () => {
  const list = [1, 2, 3, 4, 5].map(item);
  const { fetchPage } = server(list);

  const items = await collect(pageAll(fetchPage), (n) => {
    if (n === 2) list.shift(); // w1 goes; w3 moves to offset 1, before the next page's start
  });

  // The documented limit of offset paging: w3 is skipped, and nothing repeats.
  assert.equal(ids(items), "w1,w2,w4,w5");
});

test("a Hey API result is unwrapped; its error is thrown", async () => {
  const { fetchPage } = server([1, 2, 3].map(item));
  const heyApi = async (page) => ({ data: await fetchPage(page), error: undefined, response: {} });
  const failed = async () => ({ data: undefined, error: { code: "INVALID_REQUEST" }, response: {} });

  assert.equal(ids(await collect(pageAll(heyApi))), "w1,w2,w3");
  await assert.rejects(collect(pageAll(failed)), (e) => e.cause?.code === "INVALID_REQUEST");
});

test("items without an id need a key", async () => {
  const list = [{ name: "a" }, { name: "b" }, { name: "a" }];
  const fetchPage = async ({ offset }) => ({ items: list.slice(offset, offset + 2), offset, limit: 2, totalCount: 3 });

  await assert.rejects(collect(pageAll(fetchPage)), /pass `key`/);
  assert.equal((await collect(pageAll(fetchPage, { key: (x) => x.name }))).length, 2);
});

test("stops early when the consumer does", async () => {
  const { fetchPage, requests } = server([1, 2, 3, 4, 5].map(item));

  for await (const x of pageAll(fetchPage)) if (x.id === "w1") break;

  assert.equal(requests.length, 1);
});
