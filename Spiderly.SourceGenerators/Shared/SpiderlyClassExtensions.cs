using Spiderly.SourceGenerators.Models;
using System.Linq;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Reads an entity's kind (business object, readonly object, junction) and its class-level attributes.
    /// </summary>
    public static class SpiderlyClassExtensions
    {
        public static bool IsManyToMany(this SpiderlyClass c)
        {
            if (c.BaseType == null)
                return true;

            return false;
        }

        /// <summary>
        /// User : BusinessObject<long> -> true
        /// User : ReadonlyObject<long> -> false
        /// </summary>
        public static bool IsBusinessObject(this SpiderlyClass c)
        {
            return c.BaseType?.Contains($"{Helpers.BusinessObject}<") == true;
        }

        public static bool IsReadonlyObject(this SpiderlyClass c)
        {
            return c.BaseType?.Contains($"{Helpers.ReadonlyObject}<") == true;
        }

        public static bool HasUIDoNotGenerateAttribute(this SpiderlyClass entity)
        {
            return entity.Attributes.Any(x => x.Name == "UIDoNotGenerate");
        }

        public static bool HasDoNotAuthorizeAttribute(this SpiderlyClass entity)
        {
            return entity.Attributes.Any(x => x.Name == "DoNotAuthorize");
        }

        public static bool HasSpiderlyEntityAttribute(this SpiderlyClass entity)
        {
            return entity.Attributes.Any(x => x.Name == "SpiderlyEntity");
        }

        public static bool HasSpiderlyDTOAttribute(this SpiderlyClass entity)
        {
            return entity.Attributes.Any(x => x.Name == "SpiderlyDTO");
        }

        public static bool HasSpiderlyControllerAttribute(this SpiderlyClass entity)
        {
            return entity.Attributes.Any(x => x.Name == "SpiderlyController");
        }

        public static bool HasSpiderlyDataMapperAttribute(this SpiderlyClass entity)
        {
            return entity.Attributes.Any(x => x.Name == "SpiderlyDataMapper");
        }

        public static bool HasSpiderlyServiceAttribute(this SpiderlyClass entity)
        {
            return entity.Attributes.Any(x => x.Name == "SpiderlyService");
        }

        public static bool HasSpiderlyEnumAttribute(this SpiderlyClass entity)
        {
            return entity.Attributes.Any(x => x.Name == "SpiderlyEnum");
        }

        public static bool HasDisplayNameAttribute(this SpiderlyClass entity)
        {
            return entity.Attributes.Any(x => x.Name == "DisplayName");
        }

        public static bool HasM2MAttribute(this SpiderlyClass entity)
        {
            return entity.Attributes.Any(x => x.Name == "M2M");
        }
    }
}
