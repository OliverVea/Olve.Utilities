using System.Collections;
using System.Linq.Expressions;
using Olve.Utilities.Paginations;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Olve.Utilities.Tests.Paginations;

public class PaginationExtensionsTests
{
    private static readonly int[] Numbers = Enumerable.Range(0, 10).ToArray();

    private static IEnumerable<int> LazyNumbers()
    {
        foreach (var number in Numbers)
        {
            yield return number;
        }
    }

    [Test]
    public async Task Paginate_EnumerableWithOffsetPagination_ReturnsSlice()
    {
        var slice = LazyNumbers().Paginate(new OffsetPagination(7, 2));

        await Assert.That(slice.Items).IsEquivalentTo([7, 8]);
        await Assert.That(slice.Offset).IsEqualTo(7);
        await Assert.That(slice.Limit).IsEqualTo(2);
        await Assert.That(slice.TotalCount).IsEqualTo(10);
        await Assert.That(slice.Next).IsEqualTo(new OffsetPagination(9, 2));
    }

    [Test]
    public async Task Paginate_EnumerableWithOffsetPaginationAtEnd_ReturnsPartialLastSlice()
    {
        var slice = Numbers.Paginate(new OffsetPagination(8, 5));

        await Assert.That(slice.Items).IsEquivalentTo([8, 9]);
        await Assert.That(slice.HasMore).IsFalse();
        await Assert.That(slice.Next).IsNull();
    }

    [Test]
    public async Task Paginate_QueryableWithOffsetPagination_ComposesCountSkipTakeOntoQuery()
    {
        var source = new TrackingQueryable<int>(Numbers.AsQueryable());

        var slice = source.Paginate(new OffsetPagination(7, 2));

        await Assert.That(slice.Items).IsEquivalentTo([7, 8]);
        await Assert.That(slice.TotalCount).IsEqualTo(10);
        await Assert.That(source.Methods).Contains(nameof(Queryable.Count));
        await Assert.That(source.Methods).Contains(nameof(Queryable.Skip));
        await Assert.That(source.Methods).Contains(nameof(Queryable.Take));
    }

    [Test]
    [Arguments(-1, 3)]
    [Arguments(0, 0)]
    [Arguments(0, -1)]
    public async Task Paginate_InvalidPagination_Throws(int position, int size)
    {
        await Assert.That(() => Numbers.Paginate(new OffsetPagination(position, size)))
            .Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => Numbers.AsQueryable().Paginate(new OffsetPagination(position, size)))
            .Throws<ArgumentOutOfRangeException>();
    }

    /// <summary>Records the <see cref="Queryable" /> methods composed onto or executed against a query.</summary>
    private sealed class TrackingQueryable<T>(IQueryable<T> inner, List<string>? methods = null) : IQueryable<T>
    {
        public List<string> Methods { get; } = methods ?? [];

        public Type ElementType => inner.ElementType;
        public Expression Expression => inner.Expression;
        public IQueryProvider Provider => new TrackingProvider(inner.Provider, Methods);

        public IEnumerator<T> GetEnumerator() => inner.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class TrackingProvider(IQueryProvider inner, List<string> methods) : IQueryProvider
    {
        public IQueryable CreateQuery(Expression expression) => throw new NotSupportedException();

        public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
        {
            Record(expression);
            return new TrackingQueryable<TElement>(inner.CreateQuery<TElement>(expression), methods);
        }

        public object? Execute(Expression expression) => throw new NotSupportedException();

        public TResult Execute<TResult>(Expression expression)
        {
            Record(expression);
            return inner.Execute<TResult>(expression);
        }

        private void Record(Expression expression)
        {
            if (expression is MethodCallExpression call)
            {
                methods.Add(call.Method.Name);
            }
        }
    }
}
