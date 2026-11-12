extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// PCB object classes (net/component/differential-pair), rooms' class data and generic
    /// design-rule creation for every rule kind (clearance, width, diff pair, height, hole
    /// size, mask, courtyard, plane, routing via, impedance, ...). Every public static method
    /// with simple parameters is auto-registered as an MCP tool by <see cref="SdkToolGenerator"/>.
    /// </summary>
    public static partial class AltiumHelper
    {
        // ------------------------------------------------------------------ classes

        private static IPCB_ObjectClass FindPcbClass(IPCB_Board board, string name)
        {
            IPCB_ObjectClass found = null;
            ForEachPcbObject(board, PCB.TObjectId.eClassObject, "FindPcbClass", prim =>
            {
                var cls = prim as IPCB_ObjectClass;
                if (cls != null && string.Equals(SafeStr(() => cls.GetState_Name()), name, StringComparison.OrdinalIgnoreCase))
                {
                    found = cls;
                    return false;
                }
                return true;
            });
            return found;
        }

        private static List<string> ClassMembers(IPCB_ObjectClass cls)
        {
            var members = new List<string>();
            for (int i = 0; i < 10000 && members.Count < 2000; i++)
            {
                string m;
                try { m = cls.GetState_MemberName(i); } catch { break; }
                if (string.IsNullOrEmpty(m)) break;
                members.Add(m);
            }
            return members;
        }

        private static IPCB_ObjectClass CreatePcbClass(IPCB_Board board, int memberKind, string className)
        {
            object srv = GetPcbServerObject();
            object o = ((IPCB_ServerInterface)srv).Internal_PCBClassFactoryByClassMember(memberKind);
            var cls = o as IPCB_ObjectClass;
            if (cls == null) return null;
            try { cls.SetState_SuperClass(false); } catch (Exception ex) { Catch.Log(ex); }
            try { cls.SetState_MemberKind(memberKind); } catch (Exception ex) { Catch.Log(ex); }
            cls.SetState_Name(className);
            board.AddPCBObject(cls);
            return cls;
        }

        /// <summary>
        /// Creates a component class (or extends an existing one) with the given
        /// designators. designators: JSON array of designators, e.g. "[\"U1\",\"U2\"]".
        /// </summary>
        public static string PcbCreateComponentClass(string className, string designators)
        {
            if (string.IsNullOrWhiteSpace(className)) return "Error: className is required.";
            List<string> names = ParseNameList(designators);
            if (names.Count == 0) return "Error: designators must be a JSON array of designators.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            return WithPcbEdit(board, () =>
            {
                IPCB_ObjectClass cls = FindPcbClass(board, className);
                bool created = false;
                if (cls == null)
                {
                    cls = CreatePcbClass(board, (int)PCB.TClassMemberKind.eClassMemberKind_Component, className);
                    if (cls == null) return "Error: could not create the component class.";
                    created = true;
                }
                int added = 0;
                var missing = new List<string>();
                foreach (string designator in names)
                {
                    IPCB_Component comp = FindPcbComponent(board, designator);
                    if (comp == null) { missing.Add(designator); continue; }
                    try
                    {
                        cls.AddMember(comp);
                        added++;
                    }
                    catch (Exception ex) { LogCatch("PcbCreateComponentClass.Add", ex); missing.Add(designator); }
                }
                return DesignJson.ToJson(new Dictionary<string, object>
                {
                    ["success"] = true,
                    ["class_name"] = className,
                    ["class_created"] = created,
                    ["components_added"] = added,
                    ["missing"] = missing
                });
            });
        }

        /// <summary>
        /// Defines a differential pair: creates the pair object and a DifferentialPair class
        /// with the two nets. posNet/negNet are existing PCB net names.
        /// </summary>
        public static string PcbCreateDiffPair(string pairName, string posNet, string negNet)
        {
            if (string.IsNullOrWhiteSpace(pairName)) return "Error: pairName is required.";
            if (string.IsNullOrWhiteSpace(posNet) || string.IsNullOrWhiteSpace(negNet))
                return "Error: posNet and negNet are required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Net pos = FindNet(board, posNet);
            IPCB_Net neg = FindNet(board, negNet);
            if (pos == null) return "Error: net '" + posNet + "' not found on the board.";
            if (neg == null) return "Error: net '" + negNet + "' not found on the board.";

            return WithPcbEdit(board, () =>
            {
                int made = 0;
                try
                {
                    var pair = (IPCB_DifferentialPair)PcbCreate(PCB.TObjectId.eDifferentialPairObject);
                    if (pair != null)
                    {
                        pair.SetState_Name(pairName);
                        pair.SetState_PositiveNet(pos);
                        pair.SetState_NegativeNet(neg);
                        board.AddPCBObject(pair);
                        made++;
                    }
                }
                catch (Exception ex) { LogCatch("PcbCreateDiffPair.Object", ex); }

                try
                {
                    IPCB_ObjectClass cls = FindPcbClass(board, pairName);
                    if (cls == null) cls = CreatePcbClass(board, (int)PCB.TClassMemberKind.eClassMemberKind_DifferentialPair, pairName);
                    if (cls != null)
                    {
                        try { cls.AddMemberByName(posNet); } catch (Exception ex) { Catch.Log(ex); }
                        try { cls.AddMemberByName(negNet); } catch (Exception ex) { Catch.Log(ex); }
                        made++;
                    }
                }
                catch (Exception ex) { LogCatch("PcbCreateDiffPair.Class", ex); }

                return made == 0
                    ? "Error: this Altium version refused to create differential pair '" + pairName + "'."
                    : "Created differential pair '" + pairName + "' (" + posNet + " / " + negNet + ").";
            });
        }

        /// <summary>Adds nets or components to an existing class (memberNames JSON array).</summary>
        public static string PcbAddToClass(string className, string memberNames)
        {
            if (string.IsNullOrWhiteSpace(className)) return "Error: className is required.";
            List<string> names = ParseNameList(memberNames);
            if (names.Count == 0) return "Error: memberNames must be a JSON array.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_ObjectClass cls = FindPcbClass(board, className);
            if (cls == null) return "Error: class '" + className + "' not found.";

            return WithPcbEdit(board, () =>
            {
                int added = 0;
                var missing = new List<string>();
                foreach (string name in names)
                {
                    try
                    {
                        cls.AddMemberByName(name);
                        if (cls.IsMember(name)) added++;
                        else
                        {
                            IPCB_Component comp = FindPcbComponent(board, name);
                            if (comp != null) { cls.AddMember(comp); added++; }
                            else missing.Add(name);
                        }
                    }
                    catch (Exception ex) { LogCatch("PcbAddToClass", ex); missing.Add(name); }
                }
                return "Added " + added + " member(s) to '" + className + "'"
                    + (missing.Count == 0 ? "." : "; not found: " + string.Join(", ", missing) + ".");
            });
        }

        /// <summary>Removes nets/components from an existing class (memberNames JSON array).</summary>
        public static string PcbRemoveFromClass(string className, string memberNames)
        {
            if (string.IsNullOrWhiteSpace(className)) return "Error: className is required.";
            List<string> names = ParseNameList(memberNames);
            if (names.Count == 0) return "Error: memberNames must be a JSON array.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_ObjectClass cls = FindPcbClass(board, className);
            if (cls == null) return "Error: class '" + className + "' not found.";

            return WithPcbEdit(board, () =>
            {
                int removed = 0;
                foreach (string name in names)
                {
                    try
                    {
                        IPCB_Component comp = FindPcbComponent(board, name);
                        if (comp != null) cls.RemoveMember(comp);
                        else
                        {
                            IPCB_Net net = FindNet(board, name);
                            if (net != null) cls.RemoveMember(net);
                        }
                        removed++;
                    }
                    catch (Exception ex) { LogCatch("PcbRemoveFromClass", ex); }
                }
                return "Removed " + removed + " member(s) from '" + className + "'.";
            });
        }

        /// <summary>Deletes an object class (net/component/differential-pair) by name.</summary>
        public static string PcbDeleteClass(string className)
        {
            if (string.IsNullOrWhiteSpace(className)) return "Error: className is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_ObjectClass cls = FindPcbClass(board, className);
            if (cls == null) return "Error: class '" + className + "' not found.";

            return WithPcbEdit(board, () =>
            {
                board.RemovePCBObject(cls);
                return "Deleted class '" + className + "'.";
            });
        }

        /// <summary>Lists one class with its member kind and all member names.</summary>
        public static List<Dictionary<string, object>> PcbClassMembers(string className)
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;
            IPCB_ObjectClass cls = FindPcbClass(board, className);
            if (cls == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = "class '" + className + "' not found" });
                return result;
            }
            result.Add(new Dictionary<string, object>
            {
                ["Name"] = SafeStr(() => cls.GetState_Name()),
                ["MemberKind"] = SafeInt(() => cls.Internal_GetState_MemberKind()),
                ["Members"] = ClassMembers(cls)
            });
            return result;
        }

        /// <summary>Deletes a differential pair by name (pair object and its class).</summary>
        public static string PcbDeleteDiffPair(string pairName)
        {
            if (string.IsNullOrWhiteSpace(pairName)) return "Error: pairName is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            return WithPcbEdit(board, () =>
            {
                var victims = new List<IPCB_Primitive>();
                ForEachPcbObject(board, PCB.TObjectId.eDifferentialPairObject, "PcbDeleteDiffPair", prim =>
                {
                    var pair = prim as IPCB_DifferentialPair;
                    if (pair != null && string.Equals(SafeStr(() => pair.GetState_Name()), pairName, StringComparison.OrdinalIgnoreCase))
                        victims.Add(prim);
                    return true;
                });
                IPCB_ObjectClass cls = FindPcbClass(board, pairName);
                if (cls != null) victims.Add(cls);
                foreach (IPCB_Primitive v in victims) { try { board.RemovePCBObject(v); } catch (Exception ex) { Catch.Log(ex); } }
                return victims.Count == 0 ? "No differential pair '" + pairName + "' found." : "Deleted differential pair '" + pairName + "'.";
            });
        }

        // ------------------------------------------------------------------ generic design rules

        private static int? ResolveRuleKindByName(string kind)
        {
            if (string.IsNullOrWhiteSpace(kind)) return null;
            string name = kind.Trim();
            if (!name.StartsWith("eRule_", StringComparison.OrdinalIgnoreCase)) name = "eRule_" + name;
            try
            {
                object v = Enum.Parse(typeof(PCB.TRuleKind), name, ignoreCase: true);
                return (int)v;
            }
            catch (Exception ex) { Catch.Log(ex); return null; }
        }

        /// <summary>
        /// Creates ANY PCB design rule by kind. kind: TRuleKind name without the "eRule_"
        /// prefix (Clearance, MaxMinWidth, DifferentialPairsRouting, MaxMinHeight, MaxMinHoleSize,
        /// SolderMaskExpansion, PasteMaskExpansion, ComponentClearance, RoutingViaStyle,
        /// PowerPlaneClearance, PolygonConnectStyle, LayerPair, ...). scope1/scope2 are Altium
        /// query expressions ("All", "InNet('VCC')", "InNetClass('Power')", "IsComponent").
        /// propsJson: JSON object of SDK property values, e.g. {"Gap": 0.2} - numbers for
        /// integer properties are millimetres, booleans/strings/enums are passed through;
        /// use {"value":N,"raw":true} for raw integer counts.
        /// </summary>
        public static string PcbRuleCreate(string kind, string name, string scope1 = "All", string scope2 = null, string propsJson = null)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            int? ruleKind = ResolveRuleKindByName(kind);
            if (ruleKind == null) return "Error: unknown rule kind '" + kind + "'. Use a TRuleKind name such as Clearance, MaxMinWidth, DifferentialPairsRouting.";

            Dictionary<string, object> props = null;
            if (!string.IsNullOrWhiteSpace(propsJson))
            {
                try { props = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, object>>(propsJson); }
                catch (Exception ex) { return "Error: propsJson parse failed: " + ex.Message; }
            }

            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            if (FindRule(board, name) != null) return "Error: rule '" + name + "' already exists.";

            return WithPcbEdit(board, () =>
            {
                object srv = GetPcbServerObject();
                object ruleObj = ((IPCB_ServerInterface)srv).Internal_PCBRuleFactory(ruleKind.Value);
                var rule = ruleObj as IPCB_Rule;
                if (rule == null) return "Error: could not create a rule object for kind '" + kind + "'.";

                rule.SetState_Name(name);
                if (!string.IsNullOrWhiteSpace(scope1)) rule.SetState_Scope1Expression(scope1);
                if (!string.IsNullOrWhiteSpace(scope2)) rule.SetState_Scope2Expression(scope2);
                try { rule.SetState_DRCEnabled(true); } catch (Exception ex) { Catch.Log(ex); }

                var applied = new List<string>();
                var skipped = new List<string>();
                if (props != null)
                {
                    foreach (var kvp in props)
                    {
                        if (TrySetRuleProperty(rule, kvp.Key, kvp.Value)) applied.Add(kvp.Key);
                        else skipped.Add(kvp.Key);
                    }
                }

                board.AddPCBObject(rule);
                return "Created " + kind + " rule '" + name + "'"
                    + (applied.Count > 0 ? " (" + string.Join(", ", applied) + ")" : "")
                    + (skipped.Count > 0 ? ". Not supported by this SDK version: " + string.Join(", ", skipped) : "")
                    + ".";
            });
        }

        private static bool TrySetRuleProperty(IPCB_Rule rule, string key, object value)
        {
            if (string.IsNullOrWhiteSpace(key)) return false;
            try
            {
                MethodInfo setter = rule.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(m => m.Name.Equals("SetState_" + key, StringComparison.OrdinalIgnoreCase) && m.GetParameters().Length == 1);
                if (setter == null) return false;

                Type pt = setter.GetParameters()[0].ParameterType;
                bool raw = false;
                object plain = DesignJson.Plain(value);
                if (plain is Newtonsoft.Json.Linq.JObject jo)
                {
                    raw = jo["raw"] != null && Convert.ToBoolean(jo["raw"]);
                    plain = DesignJson.Plain(jo["value"]);
                }
                else if (plain is Dictionary<string, object> dict)
                {
                    raw = DesignJson.Bool(dict, "raw");
                    plain = DesignJson.Plain(dict.ContainsKey("value") ? dict["value"] : null);
                }

                object arg;
                if (pt == typeof(int))
                {
                    double num = Convert.ToDouble(plain, System.Globalization.CultureInfo.InvariantCulture);
                    arg = raw ? (object)Convert.ToInt32(num) : MMsToCoord(num);
                }
                else if (pt == typeof(double)) arg = Convert.ToDouble(plain, System.Globalization.CultureInfo.InvariantCulture);
                else if (pt == typeof(bool)) arg = Convert.ToBoolean(plain);
                else if (pt == typeof(string)) arg = Convert.ToString(plain, System.Globalization.CultureInfo.InvariantCulture);
                else if (pt.IsEnum) arg = Enum.Parse(pt, Convert.ToString(plain, System.Globalization.CultureInfo.InvariantCulture), true);
                else arg = Convert.ChangeType(plain, pt, System.Globalization.CultureInfo.InvariantCulture);

                setter.Invoke(rule, new[] { arg });
                return true;
            }
            catch (Exception ex) { LogCatch("TrySetRuleProperty." + key, ex); return false; }
        }

        /// <summary>
        /// Reads every exposed property of one design rule (kind, scopes, gap/width/height/
        /// mask/... values) as JSON.
        /// </summary>
        public static List<Dictionary<string, object>> PcbRuleGet(string name)
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;
            IPCB_Rule rule = FindRule(board, name);
            if (rule == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = "rule '" + name + "' not found" });
                return result;
            }
            result.Add(DumpRule(rule));
            return result;
        }

        private static Dictionary<string, object> DumpRule(IPCB_Rule rule)
        {
            var d = new Dictionary<string, object>
            {
                ["Name"] = SafeStr(() => rule.GetState_Name()),
                ["Kind"] = SafeInt(() => rule.Internal_GetState_RuleKind()),
                ["Scope1"] = SafeStr(() => rule.GetState_Scope1Expression()),
                ["Scope2"] = SafeStr(() => rule.GetState_Scope2Expression()),
                ["DrcEnabled"] = SafeBool(() => rule.GetState_DRCEnabled())
            };
            foreach (MethodInfo m in rule.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!m.Name.StartsWith("GetState_", StringComparison.Ordinal) || m.GetParameters().Length != 0) continue;
                Type rt = m.ReturnType;
                if (rt == typeof(void) || rt == typeof(object)) continue;
                if (!(rt == typeof(string) || rt == typeof(bool) || rt.IsPrimitive || rt.IsEnum)) continue;
                try
                {
                    object v = m.Invoke(rule, null);
                    if (v != null) d[m.Name.Substring("GetState_".Length)] = v;
                }
                catch (Exception ex) { Catch.Log(ex); }
            }
            return d;
        }

        /// <summary>Replaces the scope expressions of an existing design rule.</summary>
        public static string PcbRuleSetScopes(string name, string scope1, string scope2 = null)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            if (string.IsNullOrWhiteSpace(scope1)) return "Error: scope1 is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Rule rule = FindRule(board, name);
            if (rule == null) return "Error: rule '" + name + "' not found.";
            return WithPcbEdit(board, () =>
            {
                rule.SetState_Scope1Expression(scope1);
                if (!string.IsNullOrWhiteSpace(scope2)) rule.SetState_Scope2Expression(scope2);
                return "Updated scopes of '" + name + "': " + scope1 + (string.IsNullOrWhiteSpace(scope2) ? "" : " vs " + scope2) + ".";
            });
        }

        /// <summary>
        /// Exports every design rule as JSON (kind, scopes, all exposed properties). Use it to
        /// back up rules or to replicate a rule set on another board with pcb_rule_create.
        /// </summary>
        public static string PcbRulesExport()
        {
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return "Error: no PCB board open.";
            var rules = new List<Dictionary<string, object>>();
            ForEachPcbObject(board, PCB.TObjectId.eRuleObject, "PcbRulesExport", prim =>
            {
                var rule = prim as IPCB_Rule;
                if (rule != null) rules.Add(DumpRule(rule));
                return true;
            });
            return DesignJson.ToJson(new Dictionary<string, object> { ["count"] = rules.Count, ["rules"] = rules });
        }

        /// <summary>Parses a JSON array of names (nets, designators, class members).</summary>
        private static List<string> ParseNameList(string json)
        {
            var names = new List<string>();
            if (string.IsNullOrWhiteSpace(json)) return names;
            try
            {
                var list = Newtonsoft.Json.JsonConvert.DeserializeObject<List<object>>(json);
                if (list != null)
                {
                    foreach (object o in list)
                    {
                        string s = Convert.ToString(DesignJson.Plain(o), System.Globalization.CultureInfo.InvariantCulture);
                        if (!string.IsNullOrWhiteSpace(s)) names.Add(s.Trim());
                    }
                    return names;
                }
            }
            catch (Exception ex) { Catch.Log(ex); }
            foreach (string part in json.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                names.Add(part.Trim());
            return names;
        }
    }
}
