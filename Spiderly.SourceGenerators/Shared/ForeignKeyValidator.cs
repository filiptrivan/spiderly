using Spiderly.SourceGenerators.Models;
using System.Collections.Generic;
using System.Linq;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Compile-time validation for explicit foreign key declarations on Spiderly entities.
    /// Throws <see cref="SpiderlyGenerationException"/> carrying a located SPIDERLY### diagnostic
    /// so build output surfaces the exact entity and property where the contract is broken
    /// (instead of a CS8785 "generator failed" stack trace).
    /// </summary>
    public static class ForeignKeyValidator
    {
        public static void ValidateEntity(SpiderlyClass entity, List<SpiderlyClass> allEntities)
        {
            // Type/nullability-check every FK-bearing reference nav (M2O + 1-1 dependent) — SPIDERLY004/006.
            // Disjoint from OneToOneValidator's SPIDERLY019-022, so no double-reporting on a valid 1-1.
            foreach (SpiderlyProperty navigation in entity.Properties.Where(p => p.IsForeignKeyReferenceNav()))
            {
                ValidateForeignKeyAttributeTargets(navigation, entity);
                ValidateConventionAmbiguity(navigation, entity);
                ValidateOrderedChildParentIsWritable(navigation, entity, allEntities);

                string? fkName = navigation.ResolveExplicitForeignKeyName(entity);
                if (fkName == null)
                    continue;

                SpiderlyProperty fkProperty = entity.Properties.First(p => p.Name == fkName);
                ValidateNullabilityAlignment(navigation, fkProperty, entity);
                ValidateForeignKeyTypeMatchesPrimaryKey(navigation, fkProperty, entity, allEntities);
            }
        }

        private static void ValidateForeignKeyAttributeTargets(SpiderlyProperty navigation, SpiderlyClass entity)
        {
            string? fkFromNavAttribute = navigation.GetForeignKeyAttributeValue();
            if (fkFromNavAttribute != null && entity.Properties.Any(p => p.Name == fkFromNavAttribute) == false)
            {
                throw SpiderlyDiagnostics.Create(
                    RelationshipDiagnostics.ForeignKeyPropertyNotFound,
                    navigation.Location ?? entity.Location,
                    fkFromNavAttribute, entity.Name, navigation.Name);
            }

            foreach (SpiderlyProperty scalar in entity.Properties.Where(p => p.Type.IsBaseDataType()))
            {
                string? fkFromScalar = scalar.GetForeignKeyAttributeValue();
                if (fkFromScalar != null && entity.Properties.Any(p => p.Name == fkFromScalar) == false)
                {
                    throw SpiderlyDiagnostics.Create(
                        RelationshipDiagnostics.ForeignKeyPropertyNotFound,
                        scalar.Location ?? entity.Location,
                        fkFromScalar, entity.Name, scalar.Name);
                }
            }
        }

        private static void ValidateConventionAmbiguity(SpiderlyProperty navigation, SpiderlyClass entity)
        {
            if (navigation.HasForeignKeyAttribute())
                return;

            bool anyScalarPointsBackByAttribute = entity.Properties.Any(p =>
                p.Type.IsBaseDataType() && p.GetForeignKeyAttributeValue() == navigation.Name);
            if (anyScalarPointsBackByAttribute)
                return;

            string conventionName = $"{navigation.Name}Id";
            int conventionCandidates = entity.Properties.Count(p => p.Name == conventionName && p.Type.IsBaseDataType());

            if (conventionCandidates > 1)
            {
                throw SpiderlyDiagnostics.Create(
                    RelationshipDiagnostics.ForeignKeyAmbiguous,
                    navigation.Location ?? entity.Location,
                    entity.Name, navigation.Name, conventionName);
            }
        }

        private static void ValidateOrderedChildParentIsWritable(SpiderlyProperty navigation, SpiderlyClass entity, List<SpiderlyClass> allEntities)
        {
            if (navigation.IsServerOwned(entity) == false)
                return;

            SpiderlyClass? parent = allEntities.FirstOrDefault(c => c.Name == navigation.Type.Name);
            SpiderlyProperty? children = parent?.Properties.FirstOrDefault(p => p.Name == navigation.WithMany());

            if (parent != null && children != null && children.HasUIOrderedOneToManyAttribute())
            {
                throw SpiderlyDiagnostics.Create(
                    RelationshipDiagnostics.OrderedChildParentServerOwned,
                    navigation.Location ?? entity.Location,
                    entity.Name, navigation.Name, parent.Name, children.Name);
            }
        }

        /// <summary>
        /// The navigation's <c>[Required]</c> must agree with its explicit FK scalar's nullability. Distinct
        /// from SPIDERLY028 (<see cref="NullabilityValidator"/>), which compares ONE property's own
        /// annotation with its own <c>[Required]</c>; this compares two different properties.
        /// </summary>
        private static void ValidateNullabilityAlignment(SpiderlyProperty navigation, SpiderlyProperty fkProperty, SpiderlyClass entity)
        {
            bool navIsRequired = navigation.IsEffectivelyRequired();
            bool fkIsNullable = fkProperty.Type.IsNullable;

            if (navIsRequired && fkIsNullable)
            {
                throw SpiderlyDiagnostics.Create(
                    RelationshipDiagnostics.ForeignKeyNullabilityMismatch,
                    fkProperty.Location ?? navigation.Location ?? entity.Location,
                    entity.Name, navigation.Name, "[Required]", fkProperty.Name, "nullable", fkProperty.Type,
                    "either drop [Required] or make the FK non-nullable");
            }

            if (navIsRequired == false && fkIsNullable == false)
            {
                throw SpiderlyDiagnostics.Create(
                    RelationshipDiagnostics.ForeignKeyNullabilityMismatch,
                    fkProperty.Location ?? navigation.Location ?? entity.Location,
                    entity.Name, navigation.Name, "optional", fkProperty.Name, "non-nullable", fkProperty.Type,
                    "either add [Required] to the navigation or make the FK nullable");
            }
        }

        private static void ValidateForeignKeyTypeMatchesPrimaryKey(
            SpiderlyProperty navigation,
            SpiderlyProperty fkProperty,
            SpiderlyClass entity,
            List<SpiderlyClass> allEntities)
        {
            SpiderlyClass targetEntity = allEntities.FirstOrDefault(c => c.Name == navigation.Type.Name);
            if (targetEntity == null)
                return;

            string targetIdType = targetEntity.GetIdType(allEntities);
            string fkType = fkProperty.Type.CoreName;

            if (fkType != targetIdType)
            {
                throw SpiderlyDiagnostics.Create(
                    RelationshipDiagnostics.ForeignKeyTypeMismatch,
                    fkProperty.Location ?? entity.Location,
                    entity.Name, fkProperty.Name, fkProperty.Type, targetEntity.Name, targetIdType);
            }
        }
    }
}
