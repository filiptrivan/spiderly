using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;

namespace Spiderly.SourceGenerators.Tests;

public class SpiderlyClassExtensionsTests
{
    #region IsManyToMany

    [Fact]
    public void IsManyToMany_NullBaseType_ReturnsTrue()
    {
        SpiderlyClass c = new() { BaseType = null };
        Assert.True(c.IsManyToMany());
    }

    [Fact]
    public void IsManyToMany_WithBaseType_ReturnsFalse()
    {
        SpiderlyClass c = new() { BaseType = "BusinessObject<long>" };
        Assert.False(c.IsManyToMany());
    }

    #endregion

    #region IsBusinessObject / IsReadonlyObject

    [Fact]
    public void IsBusinessObject_BusinessObjectBase_ReturnsTrue()
    {
        SpiderlyClass c = new() { BaseType = "BusinessObject<long>" };
        Assert.True(c.IsBusinessObject());
    }

    [Fact]
    public void IsBusinessObject_ReadonlyObjectBase_ReturnsFalse()
    {
        SpiderlyClass c = new() { BaseType = "ReadonlyObject<long>" };
        Assert.False(c.IsBusinessObject());
    }

    [Fact]
    public void IsReadonlyObject_ReadonlyObjectBase_ReturnsTrue()
    {
        SpiderlyClass c = new() { BaseType = "ReadonlyObject<int>" };
        Assert.True(c.IsReadonlyObject());
    }

    [Fact]
    public void IsReadonlyObject_BusinessObjectBase_ReturnsFalse()
    {
        SpiderlyClass c = new() { BaseType = "BusinessObject<long>" };
        Assert.False(c.IsReadonlyObject());
    }

    #endregion
}
