using System.Globalization;

using Alexaka1.Analyzers.StructuredLogging.Classification;

using Microsoft.CodeAnalysis.CSharp;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests;

public sealed class ExpressionPropertyNameTests
{
    [Theory]
    [InlineData("orderId", "OrderId", "OrderId")]
    [InlineData("order.Id", "Id", "OrderId")]
    [InlineData("order?.Id", "Id", "OrderId")]
    [InlineData("order.GetId()", "Id", "OrderId")]
    [InlineData("nameof(order.Id)", "Id", "OrderId")]
    [InlineData("nameof(OrderId)", "OrderId", "OrderId")]
    [InlineData("new Order()", "Order", "Order")]
    [InlineData("(int)orderId", "OrderId", "OrderId")]
    [InlineData("order!.Id!", "Id", "OrderId")]
    [InlineData("route.Getaway", "Getaway", "RouteGetaway")]
    [InlineData("cache.Get()", "Get", "CacheGet")]
    [InlineData("order.GetCustomer().Name", "Name", "OrderGetCustomerName")]
    [InlineData("order.Id.ToString(\"N\")", "Id", "OrderId")]
    [InlineData("order?.ToString()", "Order", "Order")]
    [InlineData("orders[0].Id", "Id", "OrdersItemId")]
    [InlineData("orders?[0]", "Item", "OrdersItem")]
    [InlineData("(await LoadAsync())", "LoadAsync", "LoadAsync")]
    [InlineData("isOpen ? order.Id : 0", "Id", "OrderId")]
    [InlineData("isOpen ? 0 : order.Id", "Id", "OrderId")]
    [InlineData("this.order.Id", "Id", "OrderId")]
    [InlineData("new Shop.Order()", "Order", "Order")]
    [InlineData("new global::Order()", "Order", "Order")]
    [InlineData("new List<int>()", "List", "List")]
    [InlineData("origin.fullSync", "FullSync", "OriginFullSync")]
    [InlineData("URL.path", "Path", "UrlPath")]
    [InlineData("user.URLs.Length", "Length", "UserUrlsLength")]
    public void Suggests_leaf_and_qualified_pascal_names(string expression, string leaf, string qualified)
    {
        var syntax = SyntaxFactory.ParseExpression(expression);
        Assert.Equal(leaf,
            ExpressionPropertyName.TrySuggest(syntax, PropertyNamingStyle.PascalCase,
                ExpressionPropertyName.Kind.Leaf));
        Assert.Equal(qualified,
            ExpressionPropertyName.TrySuggest(syntax, PropertyNamingStyle.PascalCase,
                ExpressionPropertyName.Kind.Qualified));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("\"text\"")]
    [InlineData("true")]
    [InlineData("this")]
    [InlineData("string.Join(\",\", ids)")]
    [InlineData("new { Test = 1 }")]
    [InlineData("order.")]
    public void Withholds_when_no_identifier(string expression)
    {
        var syntax = SyntaxFactory.ParseExpression(expression);
        Assert.Null(ExpressionPropertyName.TrySuggest(syntax, PropertyNamingStyle.PascalCase,
            ExpressionPropertyName.Kind.Leaf));
        Assert.Null(ExpressionPropertyName.TrySuggest(syntax, PropertyNamingStyle.PascalCase,
            ExpressionPropertyName.Kind.Qualified));
    }

    [Fact]
    public void Uniquify_appends_numeric_suffix()
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        Assert.Equal("Id", ExpressionPropertyName.Uniquify("Id", used));
        Assert.Equal("Id2", ExpressionPropertyName.Uniquify("Id", used));
    }

    [Fact]
    public void Uniquify_withholds_name_when_numeric_suffixes_are_exhausted()
    {
        var used = new HashSet<string>(StringComparer.Ordinal) { "Id" };
        for (var i = 2; i < 1000; i++)
        {
            used.Add("Id" + i.ToString(CultureInfo.InvariantCulture));
        }

        Assert.Null(ExpressionPropertyName.Uniquify("Id", used));
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("12", true)]
    [InlineData("Id", false)]
    [InlineData("Id2", false)]
    [InlineData("", false)]
    public void Detects_positional_names(string name, bool expected)
    {
        Assert.Equal(expected, ExpressionPropertyName.IsPositionalName(name));
    }
}
