using System.Collections.Immutable;
using Spiderly.SourceGenerators.Shared;

namespace Spiderly.SourceGenerators.Tests;

public class TypeNameExtensionsTests
{
    #region IsBaseDataType

    [Theory]
    [InlineData("string")]
    [InlineData("bool")]
    [InlineData("bool?")]
    [InlineData("DateTime")]
    [InlineData("DateTime?")]
    [InlineData("System.DateTime")]
    [InlineData("System.DateTime?")]
    [InlineData("DateOnly")]
    [InlineData("DateOnly?")]
    [InlineData("System.DateOnly")]
    [InlineData("System.DateOnly?")]
    [InlineData("TimeOnly")]
    [InlineData("TimeOnly?")]
    [InlineData("System.TimeOnly")]
    [InlineData("System.TimeOnly?")]
    [InlineData("long")]
    [InlineData("long?")]
    [InlineData("int")]
    [InlineData("int?")]
    [InlineData("decimal")]
    [InlineData("decimal?")]
    [InlineData("float")]
    [InlineData("float?")]
    [InlineData("double")]
    [InlineData("double?")]
    [InlineData("byte")]
    [InlineData("byte?")]
    [InlineData("System.Guid")]
    [InlineData("System.Guid?")]
    [InlineData("Guid")]
    [InlineData("Guid?")]
    public void IsBaseDataType_BaseTypes_ReturnsTrue(string type)
    {
        Assert.True(type.IsBaseDataType());
    }

    [Theory]
    [InlineData("User")]
    [InlineData("Product")]
    [InlineData("List<User>")]
    [InlineData("StatusCodes")]
    public void IsBaseDataType_NonBaseTypes_ReturnsFalse(string type)
    {
        Assert.False(type.IsBaseDataType());
    }

    #endregion

    #region IsManyToOneType

    [Theory]
    [InlineData("User")]
    [InlineData("Product")]
    [InlineData("Category")]
    public void IsManyToOneType_EntityTypes_ReturnsTrue(string type)
    {
        Assert.True(type.IsManyToOneType());
    }

    [Theory]
    [InlineData("string")]
    [InlineData("int")]
    [InlineData("bool?")]
    [InlineData("List<User>")]
    [InlineData("List<long>")]
    public void IsManyToOneType_BaseOrEnumerableTypes_ReturnsFalse(string type)
    {
        Assert.False(type.IsManyToOneType());
    }

    #endregion

    #region IsOneToManyType

    [Theory]
    [InlineData("List<User>")]
    [InlineData("List<Product>")]
    public void IsOneToManyType_EntityLists_ReturnsTrue(string type)
    {
        Assert.True(type.IsOneToManyType());
    }

    [Theory]
    [InlineData("List<long>")]
    [InlineData("List<string>")]
    [InlineData("User")]
    [InlineData("string")]
    public void IsOneToManyType_NonEntityOrNonList_ReturnsFalse(string type)
    {
        Assert.False(type.IsOneToManyType());
    }

    #endregion

    #region IsEnumerable

    [Theory]
    [InlineData("List<User>")]
    [InlineData("IList<User>")]
    [InlineData("User[]")]
    public void IsEnumerable_EnumerableTypes_ReturnsTrue(string type)
    {
        Assert.True(type.IsEnumerable());
    }

    [Theory]
    [InlineData("User")]
    [InlineData("string")]
    [InlineData("int")]
    public void IsEnumerable_NonEnumerableTypes_ReturnsFalse(string type)
    {
        Assert.False(type.IsEnumerable());
    }

    #endregion

    #region WithoutNullableSuffix

    [Theory]
    [InlineData("OrderStatusCodes?", "OrderStatusCodes")]
    [InlineData("OrderStatusCodes", "OrderStatusCodes")]
    [InlineData("string?", "string")]
    [InlineData("int", "int")]
    [InlineData("OrderStatusCodes? ", "OrderStatusCodes")]
    public void WithoutNullableSuffix_StripsTrailingQuestionMark(string input, string expected)
    {
        Assert.Equal(expected, input.WithoutNullableSuffix());
    }

    [Fact]
    public void WithoutNullableSuffix_Null_ReturnsNull()
    {
        Assert.Null(((string)null!).WithoutNullableSuffix());
    }

    #endregion

    #region IsEnum (registry-aware overload)

    [Theory]
    [InlineData("OrderStatusCodes")]
    [InlineData("OrderStatusCodes?")]
    [InlineData("List<OrderStatusCodes>")]
    public void IsEnum_RegistryHit_ReturnsTrue(string type)
    {
        ImmutableArray<string> registry = ImmutableArray.Create("OrderStatusCodes", "PaymentMethodCodes");
        Assert.True(type.IsEnum(registry));
    }

    [Theory]
    [InlineData("UnknownCodes")]
    [InlineData("string")]
    [InlineData("User")]
    public void IsEnum_RegistryMiss_ReturnsFalse(string type)
    {
        ImmutableArray<string> registry = ImmutableArray.Create("OrderStatusCodes");
        Assert.False(type.IsEnum(registry));
    }

    [Fact]
    public void IsEnum_EmptyRegistry_ReturnsFalse()
    {
        Assert.False("OrderStatusCodes".IsEnum(ImmutableArray<string>.Empty));
    }

    [Fact]
    public void IsEnum_DefaultRegistry_ReturnsFalse()
    {
        Assert.False("OrderStatusCodes".IsEnum(default(ImmutableArray<string>)));
    }

    [Fact]
    public void IsEnum_NullType_ReturnsFalse()
    {
        ImmutableArray<string> registry = ImmutableArray.Create("OrderStatusCodes");
        Assert.False(((string)null!).IsEnum(registry));
    }

    #endregion
}
