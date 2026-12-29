using System.ComponentModel.DataAnnotations;
using Spiderly.Shared.Attributes.Entity;
using Spiderly.Shared.Attributes.Entity.UI;
using Spiderly.Shared.BaseEntities;

namespace __APP_NAME__.Business.Entities
{
    [SpiderlyEntity]
    [DoNotAuthorize]
    public class Depot : BusinessObject<long>
    {
        [DisplayName]
        [Required]
        [StringLength(100, MinimumLength = 1)]
        public string Name { get; set; } = null!;

        [ComplexManyToManyList]
        public virtual List<DepotArticle> DepotArticles { get; } = new();
    }
}
