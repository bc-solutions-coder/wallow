using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class RolesControllerTests
{
    private readonly RoleManager<WallowRole> _roleManager;
    private readonly IRolePermissionLookup _rolePermissionLookup;
    private readonly RolesController _controller;

    public RolesControllerTests()
    {
        IRoleStore<WallowRole> roleStore = Substitute.For<IRoleStore<WallowRole>>();
        _roleManager = Substitute.For<RoleManager<WallowRole>>(
            roleStore, null, null, null, null);
        _rolePermissionLookup = Substitute.For<IRolePermissionLookup>();
        _controller = new RolesController(_roleManager, _rolePermissionLookup);
    }
}

internal sealed class TestAsyncEnumerable<T>(IEnumerable<T> source) : EnumerableQuery<T>(source), IAsyncEnumerable<T>, IQueryable<T>
{
    IQueryProvider IQueryable.Provider => new TestAsyncQueryProvider<T>(this);

    public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        return new TestAsyncEnumerator<T>(this.AsEnumerable().GetEnumerator());
    }
}

internal sealed class TestAsyncQueryProvider<T>(IQueryable<T> source) : IAsyncQueryProvider, IQueryProvider
{
    private readonly IQueryProvider _inner = source.Provider;

    public IQueryable CreateQuery(Expression expression) => new TestAsyncEnumerable<T>(Expression.Lambda<Func<IEnumerable<T>>>(expression).Compile()());

    public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
    {
        return new TestAsyncEnumerable<TElement>(
            _inner.CreateQuery<TElement>(expression));
    }

    public object? Execute(Expression expression) => _inner.Execute(expression);

    public TResult Execute<TResult>(Expression expression) => _inner.Execute<TResult>(expression);

    public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
    {
        Type resultType = typeof(TResult).GetGenericArguments().First();
        object? enumerable = _inner.CreateQuery(expression);
        object? result = typeof(Enumerable)
            .GetMethod(nameof(Enumerable.ToList))!
            .MakeGenericMethod(resultType)
            .Invoke(null, [enumerable]);

        return (TResult)typeof(Task).GetMethod(nameof(Task.FromResult))!
            .MakeGenericMethod(result!.GetType())
            .Invoke(null, [result])!;
    }
}

internal sealed class TestAsyncEnumerator<T>(IEnumerator<T> inner) : IAsyncEnumerator<T>
{
    public T Current => inner.Current;

    public ValueTask DisposeAsync()
    {
        inner.Dispose();
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> MoveNextAsync()
    {
        return new ValueTask<bool>(inner.MoveNext());
    }
}
