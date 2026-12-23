using Alexaka1.Analyzers.StructuredLogging.Classification;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests;

public sealed class PropertyNamingTests
{
    [Theory]
    [InlineData("myProperty", "MyProperty")]
    [InlineData("My.Property", "MyProperty")]
    [InlineData("My Property", "MyProperty")]
    [InlineData("test", "Test")]
    [InlineData("user_id", "UserId")]
    [InlineData("Utf8Bytes", "Utf8Bytes")]
    [InlineData("User2Id", "User2Id")]
    [InlineData("Http2Client", "Http2Client")]
    [InlineData("iOSVersion", "IOsVersion")]
    [InlineData("point_x_y", "PointXy")]
    [InlineData("URLs", "Urls")]
    [InlineData("UserIDs", "UserIds")]
    [InlineData("ClassAIsValid", "ClassAIsValid")]
    [InlineData("_2fa", "_2fa")]
    [InlineData("Größe", "Größe")]
    [InlineData("größe", "Größe")]
    public void PascalCase(string input, string expected)
    {
        Assert.Equal(expected, PropertyNaming.Suggest(input, PropertyNamingStyle.PascalCase));
    }

    [Theory]
    [InlineData("myProperty", "myProperty")]
    [InlineData("UserId", "userId")]
    [InlineData("test", "test")]
    [InlineData("Utf8Bytes", "utf8Bytes")]
    [InlineData("User2Id", "user2Id")]
    [InlineData("Http2Client", "http2Client")]
    public void CamelCase(string input, string expected)
    {
        Assert.Equal(expected, PropertyNaming.Suggest(input, PropertyNamingStyle.CamelCase));
    }

    [Theory]
    [InlineData("myProperty", "my_property")]
    [InlineData("UserId", "user_id")]
    [InlineData("Utf8Bytes", "utf8_bytes")]
    [InlineData("User2Id", "user2_id")]
    [InlineData("Http2Client", "http2_client")]
    [InlineData("Count", "count")]
    public void SnakeCase(string input, string expected)
    {
        Assert.Equal(expected, PropertyNaming.Suggest(input, PropertyNamingStyle.SnakeCase));
    }

    [Theory]
    [InlineData("myProperty", "my.property")]
    [InlineData("UserId", "user.id")]
    [InlineData("http.response.status_code", "http.response.status.code")]
    [InlineData("Utf8Bytes", "utf8.bytes")]
    [InlineData("User2Id", "user2.id")]
    [InlineData("Http_2xx", "Http_2xx")]
    [InlineData("Http2Client", "http2.client")]
    [InlineData("Count", "count")]
    public void Elastic(string input, string expected)
    {
        Assert.Equal(expected, PropertyNaming.Suggest(input, PropertyNamingStyle.ElasticNaming));
    }

    [Theory]
    [InlineData("service.name", "service.name")]
    [InlineData("http.request.method", "http.request.method")]
    [InlineData("http.response.status_code", "http.response.status_code")]
    [InlineData("exception.type", "exception.type")]
    [InlineData("db.system.name", "db.system.name")]
    [InlineData("OrderId", "order_id")]
    [InlineData("SizeZ", "size_z")]
    [InlineData("http.response.StatusCode", "http.response.status_code")]
    [InlineData("myProperty", "my_property")]
    [InlineData("HTTP.StatusCode", "http.status_code")]
    [InlineData("ORDER_ID", "order_id")]
    [InlineData("order-id", "order_id")]
    [InlineData("service..name", "service.name")]
    [InlineData(".service.name.", "service.name")]
    [InlineData("caf\u00e9", "caf")]
    [InlineData("MyCaf\u00e9", "my_caf")]
    [InlineData("1name", "1name")]
    [InlineData("1Foo", "1Foo")]
    [InlineData("_1Foo", "_1Foo")]
    [InlineData("Utf8Bytes", "utf8_bytes")]
    [InlineData("User2Id", "user2_id")]
    [InlineData("Http2Client", "http2_client")]
    [InlineData("Count", "count")]
    public void SemanticConventions(string input, string expected)
    {
        Assert.Equal(expected, PropertyNaming.Suggest(input, PropertyNamingStyle.SemanticConventions));
    }
}
