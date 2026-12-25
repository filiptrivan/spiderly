using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Writes the delete actions of one entity's base controller.
    /// </summary>
    internal static class ControllerDeleteGenerator
    {
        internal static string? GetDeleteMethods(SpiderlyClass entity, List<SpiderlyClass> entities)
        {
            if (entity.IsReadonlyObject())
                return null;

            string entityIdType = entity.GetIdType(entities);
            string deletePermissionAttribute = Helpers.GetAuthGuardAttribute(entity, CrudCodes.Delete);

            return $$"""
        /// <summary>
        /// Deletes a {{entity.Name}} by ID.
        /// </summary>
        [HttpDelete]
        {{deletePermissionAttribute}}public virtual async Task Delete{{entity.Name}}({{entityIdType}} id)
        {
            await _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>().Delete{{entity.Name}}(id);
        }

        /// <summary>
        /// Deletes multiple {{entity.Name}} entities by their IDs.
        /// </summary>
        [HttpPost]
        {{deletePermissionAttribute}}public virtual async Task Delete{{entity.Name}}List([FromBody] List<{{entityIdType}}> ids)
        {
            await _serviceProvider.GetRequiredService<{{entity.Name}}ServiceGenerated>().Delete{{entity.Name}}List(ids);
        }
""";
        }
    }
}
