using System.Collections.Immutable;

namespace Olve.Utilities.Stores.Async;

/// <summary>
/// An <see cref="EntitySchema{T,TId}"/> seen without its type arguments, so an app can hand all its schemas to an
/// <see cref="IEntityStoreSchemaManager"/> in one list. A manager reaches the typed schema (to deserialize rows and
/// compute index entries during a backfill) through <see cref="Accept{TResult}"/>, never through reflection.
/// </summary>
public interface IEntitySchema
{
    /// <summary>The store name.</summary>
    string Name { get; }

    /// <summary>The column kinds of the primary key.</summary>
    ImmutableArray<IndexValueKind> IdKinds { get; }

    /// <summary>The declared indexes.</summary>
    ImmutableArray<EntityIndex> Indexes { get; }

    /// <summary>Calls <see cref="IEntitySchemaVisitor{TResult}.Visit{T,TId}"/> with the typed schema.</summary>
    TResult Accept<TResult>(IEntitySchemaVisitor<TResult> visitor);
}
