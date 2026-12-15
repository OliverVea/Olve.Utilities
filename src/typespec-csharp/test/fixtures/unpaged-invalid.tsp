// @unpaged misuse: each operation named `bad…` is one error (see ../lint.test.js).
import "@typespec/http";
import "@olivervea/typespec-csharp";

using Http;
using Olve.CSharp;

@service
namespace UnpagedInvalid;

model Run {
  id: string;
}

@unpaged(" ") @get @route("blank") op badEmptyReason(): Run[];
@paged @unpaged("Small.") @get @route("both") op badBoth(): Slice<Run>;
