using System;
using System.Collections.Generic;
using SCH;

namespace AI.Assistant
{
    /// <summary>
    /// Schematic audit tools: pin-level checks (duplicate pin designators, unnamed
    /// pins). Read-only. A typical part library error — two pins sharing one number —
    /// is caught here before it reaches the PCB.
    /// </summary>
    public static partial class AltiumHelper
    {
        /// <summary>
        /// Pin audit on a schematic sheet (all project sheets when sheet is empty):
        /// every component with duplicate pin designators or pins without a name.
        /// Empty result (status=clean) means no issues found.
        /// </summary>
        public static List<Dictionary<string, object>> SchPinAudit(string sheet = null)
        {
            var result = new List<Dictionary<string, object>>();
            ISch_Document doc = GetSchDocument(sheet, out string err);
            if (doc == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = err });
                return result;
            }

            ForEachSchObject(doc, SCH.TObjectId.eSchComponent, "SchPinAudit", obj =>
            {
                var comp = obj as ISch_Component;
                if (comp == null) return true;

                var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var duplicates = new List<string>();
                var unnamed = new List<string>();

                ForEachSchObject(comp, SCH.TObjectId.ePin, "SchPinAudit.Pins", pobj =>
                {
                    var pin = pobj as ISch_Pin;
                    if (pin == null) return true;
                    string des = SafeStr(() => pin.GetState_Designator());
                    if (string.IsNullOrEmpty(des)) return true;
                    string name = SafeStr(() => pin.GetState_Name());
                    if (string.IsNullOrWhiteSpace(name)) unnamed.Add(des);
                    if (seen.ContainsKey(des))
                    {
                        if (!duplicates.Contains(des)) duplicates.Add(des);
                    }
                    else seen[des] = name;
                    return true;
                });

                if (duplicates.Count > 0 || unnamed.Count > 0)
                {
                    var d = new Dictionary<string, object>
                    {
                        ["Designator"] = SchDesignatorOf(comp),
                        ["LibReference"] = SafeStr(() => comp.GetState_LibReference()),
                        ["Sheet"] = SafeStr(() => System.IO.Path.GetFileName(doc.GetState_DocumentName()))
                    };
                    if (duplicates.Count > 0) d["DuplicatePinDesignators"] = duplicates;
                    if (unnamed.Count > 0) d["UnnamedPins"] = unnamed;
                    result.Add(d);
                }
                return true;
            });

            if (result.Count == 0)
                result.Add(new Dictionary<string, object> { ["status"] = "clean", ["note"] = "No duplicate or unnamed pins found." });
            return result;
        }
    }
}
