using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Emits the methods of a [ComplexManyToManyReadonlyTable] collection: its paginated query, its
    /// paginated DTO list and its Excel export.
    /// </summary>
    internal static class ServiceComplexManyToManyTableGenerator
    {
        internal static string GetMethods(SpiderlyProperty oneToManyProperty, SpiderlyClass junctionEntity, SpiderlyClass entity)
        {
            bool hasId = junctionEntity.Properties.Any(p => p.Name == "Id");

            return $$"""
        /// <summary>
        /// Retrieves a paginated list of {{junctionEntity.Name}} entities for a complex many-to-many relationship.
        /// </summary>
        /// <param name="filterDTO">Filter and pagination parameters</param>
        /// <param name="query">The base query to paginate</param>
        /// <returns>PaginatedResult containing the query and total record count</returns>
        public async virtual Task<PaginatedResult<{{junctionEntity.Name}}>> GetPaginated{{oneToManyProperty.Name}}ResultFor{{entity.Name}}(FilterDTO filterDTO, IQueryable<{{junctionEntity.Name}}> query)
        {
            return await _deps.Context.WithTransactionAsync(async () =>
            {
                return await PaginatedResultGenerator.Build(query.AsNoTracking(), filterDTO);
            });
        }

        /// <summary>
        /// Retrieves a paginated list of {{junctionEntity.Name}} DTOs for a complex many-to-many relationship with blob data.
        /// </summary>
        /// <param name="filterDTO">Filter and pagination parameters</param>
        /// <param name="query">The base query to paginate</param>
        /// <returns>PaginatedResultDTO containing {{junctionEntity.Name}}DTO list and total record count</returns>
        public async virtual Task<PaginatedResultDTO<{{junctionEntity.Name}}DTO>> GetPaginated{{oneToManyProperty.Name}}ListFor{{entity.Name}}(FilterDTO filterDTO, IQueryable<{{junctionEntity.Name}}> query)
        {
            PaginatedResult<{{junctionEntity.Name}}> paginationResult = new();
            List<{{junctionEntity.Name}}DTO> dtoList = null!;

            await _deps.Context.WithTransactionAsync(async () =>
            {
                paginationResult = await GetPaginated{{oneToManyProperty.Name}}ResultFor{{entity.Name}}(filterDTO, query);

                dtoList = await paginationResult.Query
                    .Skip(filterDTO.First)
                    .Take(filterDTO.Rows)
                    .ProjectToType<{{junctionEntity.Name}}DTO>(Mapper.{{junctionEntity.Name}}ProjectToConfig())
                    .ToListAsync();

{{ServiceReadGenerator.GetPopulateDTOWithBlobPartsForDTOList(entity.Properties)}}
            });

            return new PaginatedResultDTO<{{junctionEntity.Name}}DTO> { Data = dtoList, TotalRecords = paginationResult.TotalRecords };
        }

        /// <summary>
        /// Exports a filtered list of {{junctionEntity.Name}} entities for a complex many-to-many relationship to Excel format.
        /// </summary>
        /// <param name="filterDTO">Filter parameters for the export</param>
        /// <param name="query">The base query to export</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>Excel file as byte array</returns>
        public async virtual Task<byte[]> Export{{oneToManyProperty.Name}}ListToExcelFor{{entity.Name}}(FilterDTO filterDTO, IQueryable<{{junctionEntity.Name}}> query, CancellationToken cancellationToken = default)
        {
            IQueryable<{{junctionEntity.Name}}DTO> exportQuery = null!;

            await _deps.Context.WithTransactionAsync(async () =>
            {
                PaginatedResult<{{junctionEntity.Name}}> paginationResult = await GetPaginated{{oneToManyProperty.Name}}ResultFor{{entity.Name}}(filterDTO, query);
                int maxRows = _deps.ExcelSettings.ExcelExportMaxRows;
                exportQuery = paginationResult.Query{{(hasId ? ".OrderBy(x => x.Id)" : "")}}
                    .Take(maxRows)
                    .ProjectToType<{{junctionEntity.Name}}DTO>(Mapper.{{junctionEntity.Name}}ExcelProjectToConfig());
            });

            string[] excelPropertiesToExclude = ExcelPropertiesToExclude.GetHeadersToExclude(new {{junctionEntity.Name}}DTO());
            return await _deps.ExcelService.FillReportTemplateAsync(
                exportQuery.AsAsyncEnumerable(),
                excelPropertiesToExclude,
                _deps.Localizer,
                cancellationToken);
        }
""";
        }
    }
}
