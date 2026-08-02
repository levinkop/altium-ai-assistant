using System;
using System.Collections.Generic;
using DXP;
using SCH;

namespace AI.Assistant
{
    public static partial class AltiumHelper
    {
        /// <summary>Lists all schematic components across all project sheets (designator, lib reference, document).</summary>
        public static List<Dictionary<string, object>> ListSchematicComponents()
        {
            var result = new List<Dictionary<string, object>>();
            try
            {
                StartSchServer();
                IDXPProject prj = GetCurrentProject();
                if (prj == null) return result;

                int docCount = prj.DM_LogicalDocumentCount();
                for (int i = 0; i < docCount; i++)
                {
                    IDXPDocument doc = prj.DM_LogicalDocuments(i);
                    if (doc == null) continue;
                    string kind = doc.DM_DocumentKind();
                    if (!kind.Equals("SCH", StringComparison.OrdinalIgnoreCase))
                        continue;

                    ISch_Document schDoc = SCH.GlobalVars.SchServer.LoadSchDocumentByPath(doc.DM_FullPath());
                    if (schDoc == null) continue;

                    object itObj = schDoc.SchIterator_Create();
                    if (itObj == null) continue;
                    SCH.ISch_Iterator it = (SCH.ISch_Iterator)itObj;
                    it.AddFilter_ObjectSet(new SCH.TObjectSet(SCH.TObjectId.eSchComponent));

                    ISch_Component comp = it.FirstSchObject() as ISch_Component;
                    while (comp != null)
                    {
                        var dict = new Dictionary<string, object>
                        {
                            ["Designator"] = comp.GetState_SchDesignator()?.GetState_Text() ?? "",
                            ["Comment"] = "",
                            ["LibReference"] = comp.GetState_DesignItemId() ?? "",
                            ["Description"] = "",
                            ["Document"] = doc.DM_FileName() ?? ""
                        };
                        result.Add(dict);
                        comp = it.NextSchObject() as ISch_Component;
                    }
                    schDoc.SchIterator_Destroy(ref it);
                }
            }
            catch { }
            return result;
        }

        /// <summary>Total schematic component count in the current project.</summary>
        public static int GetSchComponentCount()
        {
            int total = 0;
            try
            {
                StartSchServer();
                IDXPProject prj = GetCurrentProject();
                if (prj == null) return 0;

                int docCount = prj.DM_LogicalDocumentCount();
                for (int i = 0; i < docCount; i++)
                {
                    IDXPDocument doc = prj.DM_LogicalDocuments(i);
                    if (doc == null) continue;
                    string kind = doc.DM_DocumentKind();
                    if (!kind.Equals("SCH", StringComparison.OrdinalIgnoreCase))
                        continue;

                    ISch_Document schDoc = SCH.GlobalVars.SchServer.LoadSchDocumentByPath(doc.DM_FullPath());
                    if (schDoc == null) continue;

                    object itObj = schDoc.SchIterator_Create();
                    if (itObj == null) continue;
                    SCH.ISch_Iterator it = (SCH.ISch_Iterator)itObj;
                    it.AddFilter_ObjectSet(new SCH.TObjectSet(SCH.TObjectId.eSchComponent));

                    ISch_Component comp = it.FirstSchObject() as ISch_Component;
                    while (comp != null)
                    {
                        total++;
                        comp = it.NextSchObject() as ISch_Component;
                    }
                    schDoc.SchIterator_Destroy(ref it);
                }
            }
            catch { }
            return total;
        }

        /// <summary>
        /// Finds a component by designator on the schematic, opens its sheet,
        /// highlights it and zooms to it.
        /// </summary>
        public static string ShowSchematicComponent(string designator)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(designator))
                    return "Designator is empty";

                StartSchServer();
                IDXPProject prj = GetCurrentProject();
                if (prj == null) return "No project open";

                int docCount = prj.DM_LogicalDocumentCount();
                for (int i = 0; i < docCount; i++)
                {
                    IDXPDocument doc = prj.DM_LogicalDocuments(i);
                    if (doc == null) continue;
                    if (!doc.DM_DocumentKind().Equals("SCH", StringComparison.OrdinalIgnoreCase))
                        continue;

                    ISch_Document schDoc = SCH.GlobalVars.SchServer.LoadSchDocumentByPath(doc.DM_FullPath());
                    if (schDoc == null) continue;

                    object itObj = schDoc.SchIterator_Create();
                    if (itObj == null) continue;
                    SCH.ISch_Iterator it = (SCH.ISch_Iterator)itObj;
                    it.AddFilter_ObjectSet(new SCH.TObjectSet(SCH.TObjectId.eSchComponent));

                    ISch_Component comp = it.FirstSchObject() as ISch_Component;
                    while (comp != null)
                    {
                        string des = "";
                        try { des = comp.GetState_SchDesignator()?.GetState_Text(); } catch { }

                        if (!string.IsNullOrEmpty(des) && des.Equals(designator, StringComparison.OrdinalIgnoreCase))
                        {
                            ShowAndSelectComponent(schDoc, comp, doc.DM_FullPath());
                            schDoc.SchIterator_Destroy(ref it);
                            return "Found '" + des + "' on " + doc.DM_FileName() + "; document opened and component highlighted.";
                        }
                        comp = it.NextSchObject() as ISch_Component;
                    }
                    schDoc.SchIterator_Destroy(ref it);
                }
                return "Component '" + designator + "' not found in project schematic sheets";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        private static void ShowAndSelectComponent(ISch_Document schDoc, ISch_Component comp, string fullPath)
        {
            object srvDoc = null;
            try
            {
                if (DXP.GlobalVars.Client.IsDocumentOpen(fullPath))
                    srvDoc = DXP.GlobalVars.Client.Internal_GetDocumentByPath(fullPath);
            }
            catch { }
            if (srvDoc == null)
            {
                try { srvDoc = DXP.GlobalVars.Client.Internal_OpenDocument("SCH", fullPath); } catch { }
            }
            if (srvDoc != null)
            {
                try { DXP.GlobalVars.Client.ShowDocument(srvDoc); } catch { }
                try { ((IServerDocument)srvDoc).Focus(); } catch { }
            }

            try
            {
                object itObj = schDoc.SchIterator_Create();
                if (itObj != null)
                {
                    SCH.ISch_Iterator it = (SCH.ISch_Iterator)itObj;
                    it.SetState_FilterAll();
                    SCH.ISch_GraphicalObject go = it.FirstSchObject() as SCH.ISch_GraphicalObject;
                    while (go != null)
                    {
                        try { go.SetState_Selection(false); } catch { }
                        go = it.NextSchObject() as SCH.ISch_GraphicalObject;
                    }
                    schDoc.SchIterator_Destroy(ref it);
                }
            }
            catch { }

            try { comp.SetState_Selection(true); } catch { }

            object subItObj = null;
            try { subItObj = comp.SchIterator_Create(); } catch { }
            if (subItObj != null)
            {
                try
                {
                    SCH.ISch_Iterator subIt = (SCH.ISch_Iterator)subItObj;
                    subIt.SetState_FilterAll();
                    SCH.ISch_GraphicalObject go = subIt.FirstSchObject() as SCH.ISch_GraphicalObject;
                    while (go != null)
                    {
                        try { go.SetState_Selection(true); } catch { }
                        go = subIt.NextSchObject() as SCH.ISch_GraphicalObject;
                    }
                    comp.SchIterator_Destroy(ref subIt);
                }
                catch { }
            }

            try { schDoc.GraphicallyInvalidate(); } catch { }
            try { schDoc.UpdateDisplayForCurrentSheet(); } catch { }

            try
            {
                SCH.ICoordRect bbox = null;
                try { bbox = schDoc.Internal_BoundingRectangle_Selected(); } catch { }
                if (bbox == null)
                {
                    try
                    {
                        SCH.ISch_GraphicalObject go = comp as SCH.ISch_GraphicalObject;
                        if (go != null) bbox = go.Internal_BoundingRectangle();
                    }
                    catch { }
                }
                if (bbox != null && srvDoc is IServerDocument)
                {
                    object viewObj = null;
                    try { viewObj = ((IServerDocument)srvDoc).Internal_GetView(0); } catch { }
                    if (viewObj is SCH.ISDFGraphicalView gv)
                    {
                        var rect = new DXP.Rect();
                        const int Margin = 200;
                        rect.Left = bbox.GetLeft() - Margin;
                        rect.Top = bbox.GetTop() - Margin;
                        rect.Right = bbox.GetRight() + Margin;
                        rect.Bottom = bbox.GetBottom() + Margin;
                        gv.ZoomToRect(rect, true, null);
                    }
                }
            }
            catch { }

            try { RunOnView("Sch:FilterSelect", "Apply=True|Expr=IsSelected|Zoom=True|Mask=False"); } catch { }
        }
    }
}
