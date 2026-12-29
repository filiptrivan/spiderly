using Spiderly.SourceGenerators.Enums;
using Spiderly.SourceGenerators.Models;
using Spiderly.SourceGenerators.Shared;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Spiderly.SourceGenerators.Angular
{
    /// <summary>
    /// The nested form blocks of the details page: a property whose rows are edited inside the page, one form card a row.
    /// That is an ordered one-to-many (<c>[UIOrderedOneToMany]</c>) or a complex many-to-many list (<c>[ComplexManyToManyList]</c>).
    /// </summary>
    internal static class NgDetailsNestedFormBlockGenerator
    {
        /// <summary>
        /// </summary>
        /// <param name="property">eg. List<SegmentationItem> SegmentationItems</param>
        /// <param name="allEntities"></param>
        /// <param name="customDTOClasses"></param>
        /// <returns></returns>
        internal static string GetOrderedOneToManyBlock(
            SpiderlyClass entity,
            SpiderlyProperty property,
            List<SpiderlyClass> allEntities,
            List<SpiderlyClass> customDTOClasses,
            bool isFromOrderedOneToMany
        )
        {
            SpiderlyClass extractedEntity = Helpers.GetEntityByPropertyType(property, allEntities); // eg. SegmentationItem

            // Drop the child's M2O navigation that points back to the parent (we render that
            // inline form INSIDE the parent's details page, so the back-reference would be
            // redundant). Match BOTH WithMany() == parent collection name AND the property's
            // type == parent entity name — the WithMany name alone collides whenever any other
            // M2O on the child happens to use the same collection name on its own side
            // (e.g. ProjectTask.Project has WithMany("ProjectTasks"); ProjectTask.TaskCategory
            // also has WithMany("ProjectTasks") because TaskCategory has its own ProjectTasks
            // collection — checking name alone silently dropped TaskCategory's dropdown).
            List<SpiderlyProperty> propertyBlocks = extractedEntity.Properties
                .Where(x => !(x.WithMany() == property.Name && x.Type.Name == entity.Name))
                .ToList();

            return $$"""
                     <div class="col-8">
                        <spiderly-panel [toggleable]="true" [collapsed]="{{property.Name.FirstCharToLower()}}For{{entity.Name}}PanelCollapsed">
                            <panel-header [title]="t('{{property.Name}}')" icon="pi pi-list"></panel-header>
                            <panel-body [normalBottomPadding]="true">
                                @for ({{extractedEntity.Name.FirstCharToLower()}}FormGroup of {{GetOrderedOneToManyFormArray(entity, property, isFromOrderedOneToMany)}}.getFormGroups(); track {{extractedEntity.Name.FirstCharToLower()}}FormGroup.trackingId; let index = $index; let last = $last) {
                                    <index-card
                                    [index]="index"
                                    [last]="false"
                                    [crudMenu]="{{GetOrderedOneToManyFormArray(entity, property, isFromOrderedOneToMany)}}.getCrudMenuForOrderedData()"
                                    [showCrudMenu]="isAuthorizedForSave"
                                    (onMenuIconClick)="{{GetOrderedOneToManyFormArray(entity, property, isFromOrderedOneToMany)}}.lastMenuIconIndexClicked = $event"
                                    >
                                        <form [formGroup]="{{extractedEntity.Name.FirstCharToLower()}}FormGroup" class="spiderly-grid">
{{string.Join("\n", NgDetailsPropertyBlockGenerator.GetPropertyBlocks(propertyBlocks, extractedEntity, allEntities, customDTOClasses, isFromOrderedOneToMany: true))}}
                                            <ng-container *ngIf="additionalContentTemplateFor{{property.Name}}For{{entity.Name}}">
                                                <ng-container *ngTemplateOutlet="additionalContentTemplateFor{{property.Name}}For{{entity.Name}}; context: { $implicit: {{extractedEntity.Name.FirstCharToLower()}}FormGroup, formGroup: {{extractedEntity.Name.FirstCharToLower()}}FormGroup, index: index, last: last }"></ng-container>
                                            </ng-container>
                                        </form>
                                    </index-card>
                                }

                                <div class="panel-add-button">
                                    <spiderly-button [disabled]="!isAuthorizedForSave" (onClick)="{{GetOrderedOneToManyFormArray(entity, property, isFromOrderedOneToMany)}}.addNewFormGroup(null)" [label]="t('AddNew{{Helpers.ExtractTypeFromGenericType(property.Type)}}')" icon="pi pi-plus"></spiderly-button>
                                </div>

                            </panel-body>
                        </spiderly-panel>
                    </div>
""";
        }

        internal static string GetOrderedOneToManyFormArray(SpiderlyClass entity, SpiderlyProperty property, bool isFromOrderedOneToMany)
        {
            if (isFromOrderedOneToMany)
                return $"{entity.Name.FirstCharToLower()}FormGroup.controls.ordered{property.Name}SaveBodyDTO";
            else
                return $"this.parentFormGroup.controls.ordered{property.Name}SaveBodyDTO";
        }

        internal static string GetComplexManyToManyListBlock(
            SpiderlyClass entity,
            SpiderlyProperty property,
            List<SpiderlyClass> allEntities,
            bool isFromOrderedOneToMany
        )
        {
            var (junctionEntity, currentSideM2MProperty, otherSideM2MProperty, otherSideEntity) = ResolveComplexManyToManyListInfo(entity, property, allEntities);

            string formArrayAccess = GetComplexManyToManyListFormArray(entity, property, isFromOrderedOneToMany);
            string junctionFormGroupVar = $"{junctionEntity.Name.FirstCharToLower()}FormGroup";

            string currentSideFKName = $"{currentSideM2MProperty.Name}Id";
            string otherSideFKName = $"{otherSideM2MProperty.Name}Id";

            // The FK scalars are the row's identity, not editable data: the other side already names
            // the card (its DisplayName header) and the current side is the form's own parent. They
            // stay in the form model for the save round-trip — they just don't render as inputs.
            // A server-owned column stays there too, and the save keeps its stored value.
            List<SpiderlyProperty> additionalFields = junctionEntity.Properties
                .Where(p => !p.IsManyToOneType() && !p.Type.IsOneToManyType() && !p.HasUIDoNotGenerateAttribute() && !p.IsServerOwned())
                .Where(p => p.Name != currentSideFKName && p.Name != otherSideFKName)
                .ToList();

            StringBuilder fieldsHtml = new();
            foreach (SpiderlyProperty field in additionalFields)
            {
                UIControlTypeCodes controlType = NgDetailsControlType.GetUIControlType(field);
                string controlTag = NgDetailsControlType.GetUIStringControlType(controlType);
                string? formControlName = field.Name.FirstCharToLower();

                string controlAttr = $"[control]=\"{junctionFormGroupVar}.getControl('{formControlName}')\"";

                if (controlType == UIControlTypeCodes.Decimal)
                    controlAttr += $" [decimal]=\"true\" [maxFractionDigits]=\"{field.GetDecimalScale()}\"";

                fieldsHtml.AppendLine($$"""
                                            <div class="col-8">
                                                <{{controlTag}} {{controlAttr}}></{{controlTag}}>
                                            </div>
""");
            }

            return $$"""
                     <div class="col-8">
                        <spiderly-panel [toggleable]="true" [collapsed]="{{property.Name.FirstCharToLower()}}For{{entity.Name}}PanelCollapsed">
                            <panel-header [title]="t('{{property.Name}}')" icon="pi pi-list"></panel-header>
                            <panel-body [normalBottomPadding]="true">
                                @for ({{junctionFormGroupVar}} of {{formArrayAccess}}.getFormGroups(); track {{junctionFormGroupVar}}.trackingId; let index = $index) {
                                    <index-card
                                    [index]="index"
                                    [last]="false"
                                    [header]="{{junctionFormGroupVar}}.getControl('{{otherSideM2MProperty.Name.FirstCharToLower()}}DisplayName')?.getRawValue()"
                                    [showCrudMenu]="false"
                                    >
                                        <form [formGroup]="{{junctionFormGroupVar}}" class="spiderly-grid">
{{fieldsHtml}}
                                        </form>
                                    </index-card>
                                }

                            </panel-body>
                        </spiderly-panel>
                    </div>
""";
        }

        private static (SpiderlyClass JunctionEntity, SpiderlyProperty CurrentSideM2MProperty, SpiderlyProperty OtherSideM2MProperty, SpiderlyClass OtherSideEntity) ResolveComplexManyToManyListInfo(
            SpiderlyClass entity,
            SpiderlyProperty property,
            List<SpiderlyClass> allEntities
        )
        {
            SpiderlyClass junctionEntity = allEntities.Single(x => x.Name == Helpers.ExtractTypeFromGenericType(property.Type));

            SpiderlyProperty currentSideM2MProperty = junctionEntity.Properties
                .Single(x =>
                    x.HasM2MWithManyAttribute() &&
                    x.Type.Name == entity.Name &&
                    x.Attributes.Any(a => a.Name == "M2MWithMany" && a.Value == property.Name)
                );

            SpiderlyProperty otherSideM2MProperty = junctionEntity.Properties
                .Where(x => x.HasM2MWithManyAttribute())
                .Single(x => x != currentSideM2MProperty);

            SpiderlyClass otherSideEntity = allEntities.Single(x => x.Name == otherSideM2MProperty.Type.Name);

            return (junctionEntity, currentSideM2MProperty, otherSideM2MProperty, otherSideEntity);
        }

        private static string GetComplexManyToManyListFormArray(SpiderlyClass entity, SpiderlyProperty property, bool isFromOrderedOneToMany)
        {
            if (isFromOrderedOneToMany)
                return $"{entity.Name.FirstCharToLower()}FormGroup.controls.{property.Name.FirstCharToLower()}";
            else
                return $"this.parentFormGroup.controls.{property.Name.FirstCharToLower()}";
        }
    }
}
