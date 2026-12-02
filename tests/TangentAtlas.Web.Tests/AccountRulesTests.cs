// <copyright file="AccountRulesTests.cs" company="Tangent Atlas">
//    Copyright © Tangent Atlas. All rights reserved.
// </copyright>
// <author>Donald Airey</author>
namespace TangentAtlas.Web.Tests;

using System.Security.Claims;
using TangentAtlas.Web.Identity;

public class AccountRulesTests
{
    [Theory]
    [InlineData(null, "/dashboard")]
    [InlineData("", "/dashboard")]
    [InlineData("/investments", "/investments")]
    [InlineData("https://evil.example/", "/dashboard")]
    [InlineData("//evil.example/", "/dashboard")]
    [InlineData("/\\evil.example/", "/dashboard")]
    public void SignInReturnsOnlyToThisSite(string? returnUrl, string expected) =>
        Assert.Equal(expected, AccountEndpoints.LocalOrHome(returnUrl));

    [Fact]
    public void APersonWithoutAnObjectIdIsNobody() =>
        Assert.Null(SignedInPerson.From(new ClaimsPrincipal(new ClaimsIdentity([new Claim("email", "pat@example.com")], "test"))));

    [Fact]
    public void ARealNameIsShown()
    {
        var person = SignedInPerson.From(new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("oid", "x"), new Claim("name", "Pat Lee"), new Claim("email", "pat@example.com")], "test")));

        Assert.Equal("Pat Lee", person?.DisplayName);
    }
}
