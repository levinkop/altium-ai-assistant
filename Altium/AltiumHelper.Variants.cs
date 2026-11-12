extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using DXP;

namespace AI.Assistant
{
    /// <summary>
    /// Assembly variants: create/list/select/delete project variants, mark components as
    /// not-fitted or alternate, and export a variant-aware BOM. Every public static method
    /// with simple parameters is auto-registered as an MCP tool by <see cref="SdkToolGenerator"/>.
    /// </summary>
    public static partial class AltiumHelper
    {
        private static EDP.IProject AsEdpProject()
        {
            try { return GetCurrentProject() as EDP.IProject; }
            catch (Exception ex) { LogCatch("AsEdpProject", ex); return null; }
        }

        private static EDP.IProjectVariant FindVariant(EDP.IProject prj, string name)
        {
            if (prj == null || string.IsNullOrWhiteSpace(name)) return null;
            int n = SafeInt(() => prj.DM_ProjectVariantCount());
            for (int i = 0; i < n; i++)
            {
                var v = prj.Internal_DM_ProjectVariants(i) as EDP.IProjectVariant;
                if (v == null) continue;
                if (string.Equals(SafeStr(() => v.DM_Name()), name, StringComparison.OrdinalIgnoreCase)) return v;
            }
            return null;
        }

        private static string VariantKindName(int kind)
        {
            switch (kind)
            {
                case (int)EDP.TVariationKind.eVariation_NotFitted: return "not_fitted";
                case (int)EDP.TVariationKind.eVariation_Alternate: return "alternate";
                default: return "fitted";
            }
        }

        private static int VariantKindOf(string kind)
        {
            switch ((kind ?? "not_fitted").Trim().ToLowerInvariant())
            {
                case "fitted": case "fit": case "none": return (int)EDP.TVariationKind.eVariation_None;
                case "alternate": case "alt": return (int)EDP.TVariationKind.eVariation_Alternate;
                default: return (int)EDP.TVariationKind.eVariation_NotFitted;
            }
        }

        /// <summary>Designator -> schematic UniqueId across all project sheets.</summary>
        private static Dictionary<string, string> DesignatorToUniqueId()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var sheet in SchListSheets())
                {
                    string path = sheet.TryGetValue("FullPath", out object p) ? p?.ToString() : null;
                    foreach (var comp in SchListComponents(null, path))
                    {
                        if (!comp.ContainsKey("Designator") || !comp.ContainsKey("UniqueId")) continue;
                        string des = comp["Designator"]?.ToString();
                        string uid = comp["UniqueId"]?.ToString();
                        if (!string.IsNullOrWhiteSpace(des) && !string.IsNullOrWhiteSpace(uid) && !map.ContainsKey(des))
                            map[des] = uid;
                    }
                }
            }
            catch (Exception ex) { LogCatch("DesignatorToUniqueId", ex); }
            return map;
        }

        /// <summary>UniqueId -> variation kind/alternate for one variant.</summary>
        private static Dictionary<string, Dictionary<string, object>> VariantVariations(EDP.IProjectVariant variant)
        {
            var map = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            if (variant == null) return map;
            int n = SafeInt(() => variant.DM_VariationCount());
            for (int i = 0; i < n; i++)
            {
                var v = variant.Internal_DM_Variations(i) as EDP.IComponentVariation;
                if (v == null) continue;
                string uid = SafeStr(() => v.DM_UniqueId());
                if (string.IsNullOrWhiteSpace(uid)) continue;
                map[uid] = new Dictionary<string, object>
                {
                    ["Kind"] = SafeInt(() => v.Internal_DM_VariationKind()),
                    ["Alternate"] = SafeStr(() => v.DM_AlternatePart())
                };
            }
            return map;
        }

        /// <summary>
        /// Creates a new project assembly variant. Example: {"name": "No WiFi",
        /// "description": "Cost-down build without the WiFi module"}.
        /// </summary>
        public static string ProjectAddVariant(string name, string description = null)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            EDP.IProject prj = AsEdpProject();
            if (prj == null) return "Error: no project is open.";
            if (FindVariant(prj, name) != null) return "Error: variant '" + name + "' already exists.";

            try
            {
                var variant = prj.Internal_DM_AddProjectVariant() as EDP.IProjectVariant;
                if (variant == null) return "Error: this Altium version does not support project variants.";
                variant.DM_SetName(name);
                if (!string.IsNullOrWhiteSpace(description)) variant.DM_SetDescription(description);
                return "Created project variant '" + name + "'.";
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        /// <summary>Lists project variants with component variations and marks the current one.</summary>
        public static List<Dictionary<string, object>> ProjectListVariants()
        {
            var result = new List<Dictionary<string, object>>();
            EDP.IProject prj = AsEdpProject();
            if (prj == null) return result;

            var current = prj.Internal_DM_CurrentProjectVariant() as EDP.IProjectVariant;
            string currentName = current == null ? null : SafeStr(() => current.DM_Name());
            int n = SafeInt(() => prj.DM_ProjectVariantCount());
            for (int i = 0; i < n; i++)
            {
                var v = prj.Internal_DM_ProjectVariants(i) as EDP.IProjectVariant;
                if (v == null) continue;
                var variations = new List<Dictionary<string, object>>();
                int vc = SafeInt(() => v.DM_VariationCount());
                for (int k = 0; k < vc; k++)
                {
                    var cv = v.Internal_DM_Variations(k) as EDP.IComponentVariation;
                    if (cv == null) continue;
                    variations.Add(new Dictionary<string, object>
                    {
                        ["UniqueId"] = SafeStr(() => cv.DM_UniqueId()),
                        ["Kind"] = VariantKindName(SafeInt(() => cv.Internal_DM_VariationKind())),
                        ["Alternate"] = SafeStr(() => cv.DM_AlternatePart())
                    });
                }
                string name = SafeStr(() => v.DM_Name());
                result.Add(new Dictionary<string, object>
                {
                    ["Name"] = name,
                    ["Description"] = SafeStr(() => v.DM_Description()),
                    ["IsCurrent"] = string.Equals(name, currentName, StringComparison.OrdinalIgnoreCase),
                    ["Variations"] = variations
                });
            }
            return result;
        }

        /// <summary>Marks a schematic component in a variant: kind fitted|not_fitted|alternate,
        /// alternatePart is the alternate MPN/part number for kind=alternate.</summary>
        public static string VariantAddComponent(string variantName, string designator, string kind = "not_fitted", string alternatePart = null)
        {
            if (string.IsNullOrWhiteSpace(variantName)) return "Error: variantName is required.";
            if (string.IsNullOrWhiteSpace(designator)) return "Error: designator is required.";
            EDP.IProject prj = AsEdpProject();
            if (prj == null) return "Error: no project is open.";
            EDP.IProjectVariant variant = FindVariant(prj, variantName);
            if (variant == null) return "Error: variant '" + variantName + "' not found. Use project_list_variants.";

            Dictionary<string, string> ids = DesignatorToUniqueId();
            if (!ids.TryGetValue(designator, out string uid))
                return "Error: component '" + designator + "' not found in the project schematics.";

            try
            {
                var variation = variant.Internal_DM_FindComponentVariationByDesignator(designator) as EDP.IComponentVariation;
                if (variation == null) variation = variant.Internal_DM_AddComponentVariation() as EDP.IComponentVariation;
                if (variation == null) return "Error: could not add a component variation.";

                variation.DM_SetUniqueId(uid);
                variation.DM_SetVariationKind(VariantKindOf(kind));
                if (!string.IsNullOrWhiteSpace(alternatePart)) variation.DM_SetAlternatePart(alternatePart);
                return "Variant '" + variantName + "': " + designator + " -> " + kind
                    + (string.IsNullOrWhiteSpace(alternatePart) ? "" : " (" + alternatePart + ")") + ".";
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        /// <summary>Makes a variant the active one (used by BOM/output jobs).</summary>
        public static string ProjectSetVariant(string name)
        {
            EDP.IProject prj = AsEdpProject();
            if (prj == null) return "Error: no project is open.";
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            EDP.IProjectVariant variant = FindVariant(prj, name);
            if (variant == null) return "Error: variant '" + name + "' not found.";
            try
            {
                prj.DM_SetCurrentProjectVariant(variant);
                return "Current project variant is now '" + name + "'.";
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        /// <summary>Deletes a project variant by name.</summary>
        public static string ProjectDeleteVariant(string name)
        {
            EDP.IProject prj = AsEdpProject();
            if (prj == null) return "Error: no project is open.";
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            int n = SafeInt(() => prj.DM_ProjectVariantCount());
            for (int i = 0; i < n; i++)
            {
                var v = prj.Internal_DM_ProjectVariants(i) as EDP.IProjectVariant;
                if (v != null && string.Equals(SafeStr(() => v.DM_Name()), name, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        prj.DM_RemoveProjectVariant(i);
                        return "Deleted project variant '" + name + "'.";
                    }
                    catch (Exception ex) { return "Error: " + ex.Message; }
                }
            }
            return "Error: variant '" + name + "' not found.";
        }

        /// <summary>
        /// Variant-aware BOM: same source as bom_extract but marks not-fitted/alternate parts.
        /// grouped=true merges by comment+footprint. Example: {"variantName": "No WiFi"}.
        /// </summary>
        public static string BomExtractVariant(string variantName, bool grouped = true)
        {
            if (string.IsNullOrWhiteSpace(variantName)) return "Error: variantName is required.";
            EDP.IProject prj = AsEdpProject();
            if (prj == null) return "Error: no project is open.";
            EDP.IProjectVariant variant = FindVariant(prj, variantName);
            if (variant == null) return "Error: variant '" + variantName + "' not found.";

            Dictionary<string, Dictionary<string, object>> variations = VariantVariations(variant);
            List<BomRow> rows = CollectBom(null);
            if (rows.Count == 0) return "Error: no schematic components found.";

            var state = new Dictionary<BomRow, Dictionary<string, object>>();
            foreach (BomRow row in rows)
            {
                Dictionary<string, object> v = null;
                if (!string.IsNullOrWhiteSpace(row.UniqueId)) variations.TryGetValue(row.UniqueId, out v);
                state[row] = v;
            }

            if (!grouped)
            {
                var list = rows.Select(r => new Dictionary<string, object>
                {
                    ["Designator"] = r.Designator,
                    ["Comment"] = r.Comment,
                    ["Footprint"] = r.Footprint,
                    ["Sheet"] = r.Sheet,
                    ["VariantKind"] = state[r] == null ? "fitted" : VariantKindName(Convert.ToInt32(state[r]["Kind"])),
                    ["Alternate"] = state[r] == null ? null : state[r]["Alternate"],
                    ["Parameters"] = r.Parameters
                }).ToList();
                return DesignJson.ToJson(new Dictionary<string, object>
                {
                    ["variant"] = variantName,
                    ["rows"] = list,
                    ["count"] = list.Count
                });
            }

            var groups = rows.GroupBy(r => (r.Comment ?? "") + "|" + (r.Footprint ?? ""))
                .Select(g =>
                {
                    var fitted = g.Where(r => state[r] == null || Convert.ToInt32(state[r]["Kind"]) == (int)EDP.TVariationKind.eVariation_None).ToList();
                    var dnp = g.Where(r => state[r] != null && Convert.ToInt32(state[r]["Kind"]) == (int)EDP.TVariationKind.eVariation_NotFitted).ToList();
                    var alt = g.Where(r => state[r] != null && Convert.ToInt32(state[r]["Kind"]) == (int)EDP.TVariationKind.eVariation_Alternate).ToList();
                    return new Dictionary<string, object>
                    {
                        ["Comment"] = g.First().Comment,
                        ["Footprint"] = g.First().Footprint,
                        ["Qty"] = fitted.Count,
                        ["Designators"] = string.Join(",", fitted.Select(r => r.Designator).OrderBy(d => d)),
                        ["DnpDesignators"] = string.Join(",", dnp.Select(r => r.Designator).OrderBy(d => d)),
                        ["Alternates"] = string.Join(",", alt.Select(r => r.Designator + "=" + (state[r]["Alternate"] ?? "")).OrderBy(d => d))
                    };
                })
                .OrderBy(g => Convert.ToString(g["Comment"]))
                .ToList();

            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["variant"] = variantName,
                ["groups"] = groups,
                ["count"] = groups.Count
            });
        }
    }
}
