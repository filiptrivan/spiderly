using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;

namespace Spiderly.SourceGenerators.Tests;

public class DTOShapeExtensionsTests
{
    #region GetDTOBaseType

    [Fact]
    public void GetDTOBaseType_GenericBase_InsertsDTO()
    {
        SpiderlyClass c = new() { BaseType = "BusinessObject<long>" };
        Assert.Equal("BusinessObjectDTO<long>", c.GetDTOBaseType());
    }

    [Fact]
    public void GetDTOBaseType_NonGenericBase_AppendsDTO()
    {
        SpiderlyClass c = new() { BaseType = "CustomBase" };
        Assert.Equal("CustomBaseDTO", c.GetDTOBaseType());
    }

    [Fact]
    public void GetDTOBaseType_NullBase_ReturnsNull()
    {
        SpiderlyClass c = new() { BaseType = null };
        Assert.Null(c.GetDTOBaseType());
    }

    #endregion
}
