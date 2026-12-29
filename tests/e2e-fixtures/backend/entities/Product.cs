using System.ComponentModel.DataAnnotations;
using Spiderly.Shared.Attributes.Entity;
using Spiderly.Shared.Attributes.Entity.UI;
using Spiderly.Shared.BaseEntities;
using Spiderly.Shared.Enums;

namespace __APP_NAME__.Business.Entities
{
    [SpiderlyEntity]
    [DoNotAuthorize]
    public class Product : BusinessObject<int>
    {
        [DisplayName]
        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = null!;

        [UIControlType(nameof(UIControlTypeCodes.TextArea))]
        [MaxLength(500)]
        public string? Description { get; set; }

        [Required]
        [Range(0.01, 999999.99)]
        public decimal Price { get; set; }

        [Range(0, 999999)]
        public int Stock { get; set; }

        public bool? IsActive { get; set; }

        [DiskStorage]
        [AcceptedFileTypes("video/mp4")]
        [MaxFileSize(2_000_000)]
        [StringLength(1000)]
        public string? VideoUrl { get; set; }

        [DiskStorage]
        [AcceptedFileTypes("video/mp4")]
        [MaxFileSize(52_428_800)]
        [StringLength(1000)]
        public string? LargeVideoUrl { get; set; }

        // product-crud.spec.ts checks that the generated save never writes it.
        [SystemColumn]
        public DateTime? LastViewedAt { get; set; }

        // The link form of the same rule: an explicit foreign key under a marked navigation.
        public byte? SuggestedCategoryId { get; set; }
        [ReadOnly]
        [WithMany(nameof(TaskCategory.SuggestedProducts))]
        public virtual TaskCategory? SuggestedCategory { get; set; }

        public virtual ProjectCharter? ReferenceCharter { get; set; }
    }
}
