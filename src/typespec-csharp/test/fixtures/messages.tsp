// A contract of types only, such as the messages of a WebSocket: no @service and no operations.
// @emitTypes emits every model, enum and named union declared in the marked namespace (sub-namespaces too),
// and single marked types elsewhere. test/emitter.test.js snapshots the output; tests/Olve.TypeSpec.AotSmoke
// round-trips both unions under Native AOT.
import "@olivervea/typespec-csharp";

namespace Shared {
  /** Declared outside the marked namespace: emitted because a message uses it. */
  enum Power {
    on,
    off,
  }

  /** Declared outside and used by nothing: not emitted. */
  model Unused {
    x: string;
  }

  /** Marked on its own, outside the marked namespace: emitted. */
  @Olve.CSharp.emitTypes
  model Marked {
    note: string;
  }
}

@Olve.CSharp.emitTypes
namespace Messages {
  /** A numeric enum no message uses: emitted, being declared here. */
  enum CloseCode {
    refused: 4001,
    replaced: 4004,
  }

  model Line {
    seq: uint32;
    text: string;
  }

  model Hello {
    type: "hello";
    id: uint32;
    firmware: string;
  }

  model State {
    type: "state";
    id: uint32;
    power: Shared.Power;

    /** Null while off. */
    input: int32 | null;
  }

  model Lines {
    type: "lines";
    id: uint32;
    lines: Line[];
    replay?: boolean;
  }

  /** What a client sends, told apart by `type`. */
  @discriminated(#{ envelope: "none", discriminatorPropertyName: "type" })
  union ClientMessage {
    hello: Hello,
    state: State,
    lines: Lines,
  }

  model Welcome {
    type: "welcome";
    id: uint32;
    replyTo: uint32;
  }

  model Press {
    type: "press";
    id: uint32;
    input: int32;
  }

  /** What a server sends, told apart by `type`. */
  @discriminated(#{ envelope: "none", discriminatorPropertyName: "type" })
  union ServerMessage {
    welcome: Welcome,
    press: Press,
  }

  /** In no union: emitted on its own. */
  model Health {
    rssi: int32;
    uptimeSeconds: uint32;
  }

  /** A template declaration: only its instances are types, so it isn't emitted. */
  model Envelope<T> {
    body: T;
  }

  namespace Nested {
    /** Declared in a sub-namespace: emitted too. */
    model Note {
      text: string;
    }
  }
}
