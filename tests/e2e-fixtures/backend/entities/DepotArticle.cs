using Spiderly.Shared.Attributes.Entity;

namespace __APP_NAME__.Business.Entities
{
    // The one keyless junction of the fixtures, with a writable column and server-owned ones.
    [M2M]
    [SpiderlyEntity]
    public class DepotArticle
    {
        public long DepotId { get; set; }

        [CascadeDelete]
        [M2MWithMany(nameof(Depot.DepotArticles))]
        public virtual Depot Depot { get; set; } = null!;

        public byte ArticleId { get; set; }

        [CascadeDelete]
        [M2MWithMany(nameof(Article.DepotArticles))]
        public virtual Article Article { get; set; } = null!;

        public int Stock { get; set; }

        [ReadOnly]
        public int Counter { get; set; }

        [SystemColumn]
        public DateTime? SyncedAt { get; set; }
    }
}
