using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Net
{
    /// <summary>
    /// Emits the service methods of each collection property of an entity. It picks the collection's
    /// kind and leaves its methods to that kind's generator.
    /// </summary>
    internal static class ServiceOneToManyGenerator
    {
        internal static List<string> GetOneToManyMethods(SpiderlyClass entity, List<SpiderlyClass> allEntityClasses)
        {
            List<string> result = new();

            foreach (SpiderlyProperty oneToManyProperty in entity.Properties.Where(prop => prop.Type.IsOneToManyType())) // List<Role> Roles
            {
                SpiderlyClass extractedPropertyEntity = allEntityClasses.Single(x => x.Name == Helpers.ExtractTypeFromGenericType(oneToManyProperty.Type)); // Role

                if (extractedPropertyEntity.HasM2MAttribute()) // Complex M2M
                {
                    SpiderlyProperty m2mProperty = extractedPropertyEntity.Properties
                        .SingleOrDefault(x =>
                            x.HasM2MWithManyAttribute() &&
                            x.Type.Name == entity.Name &&
                            x.Attributes.Any(x => x.Name == "M2MWithMany" && x.Value == oneToManyProperty.Name)
                        );

                    if (m2mProperty == null)
                    {
                        throw SpiderlyDiagnostics.Create(
                            RelationshipDiagnostics.OneToManyMissingM2MWithMany,
                            oneToManyProperty.Location ?? entity.Location,
                            entity.Name);
                    }

                    if (oneToManyProperty.HasComplexManyToManyReadonlyTableAttribute())
                    {
                        result.Add(ServiceComplexManyToManyTableGenerator.GetMethods(oneToManyProperty, extractedPropertyEntity, entity));
                    }
                    else if (oneToManyProperty.HasComplexManyToManyListAttribute())
                    {
                        result.Add(ServiceComplexManyToManyListGenerator.GetMethods(oneToManyProperty, extractedPropertyEntity, m2mProperty, entity, allEntityClasses));
                    }

                    continue;
                }

                // Past the junction branch: ServiceOneToManyListGenerator and ServiceSimpleManyToManyGenerator
                // call extractedPropertyEntity.GetIdType, and a [ComplexManyToManyList] junction has no id type.
                SpiderlyProperty manyToOneProperty = extractedPropertyEntity.GetManyToOnePropertyWithManyAttribute(entity.Name, oneToManyProperty.Name); // Many to one property from the other side
                SpiderlyProperty? extractedEntityManyToManyProperty = Helpers.GetOppositeManyToManyProperty(oneToManyProperty, extractedPropertyEntity, entity, allEntityClasses);

                if (manyToOneProperty != null) // One To Many
                {
                    result.Add(ServiceOneToManyListGenerator.GetMethods(oneToManyProperty, extractedPropertyEntity, manyToOneProperty, entity, allEntityClasses));
                }
                else if (extractedEntityManyToManyProperty != null) // Simple Many To Many
                {
                    result.Add(ServiceSimpleManyToManyGenerator.GetMethods(oneToManyProperty, extractedPropertyEntity, extractedEntityManyToManyProperty, entity, allEntityClasses));
                }
            }

            return result;
        }
    }
}
