using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    public static class SdkInvoker
    {
        private static readonly object Sync = new object();
        private static readonly Dictionary<string, object> Refs = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private static readonly Queue<string> RefOrder = new Queue<string>();
        private const int MaxRefs = 200;
        private static long _refCounter;

        private static volatile Dictionary<string, List<MethodInfo>> _methods;
        private static volatile Dictionary<string, List<Type>> _typesBySimple;
        private static volatile Dictionary<string, Type> _typesByFull;

        /// <summary>Stores a SDK object ref under <paramref name="id"/>, evicting the
        /// oldest stored ref once <see cref="MaxRefs"/> is exceeded so repeated sdk_invoke
        /// calls cannot grow the store (and pin COM RCWs) without bound.</summary>
        private static void StoreRef(string id, object value)
        {
            if (Refs.ContainsKey(id))
            {
                // Re-storing refreshes the eviction position so a frequently reused ref
                // does not linger near the head of the queue and get evicted while active.
                Refs[id] = value;
                var requeued = RefOrder.Where(x => !string.Equals(x, id, StringComparison.OrdinalIgnoreCase)).ToList();
                RefOrder.Clear();
                foreach (string q in requeued) RefOrder.Enqueue(q);
                RefOrder.Enqueue(id);
                return;
            }
            Refs[id] = value;
            RefOrder.Enqueue(id);
            while (Refs.Count > MaxRefs && RefOrder.Count > 0)
            {
                string oldest = RefOrder.Dequeue();
                if (Refs.ContainsKey(oldest))
                    Refs.Remove(oldest);
            }
        }

        private static readonly Dictionary<string, Func<object>> Roots = new Dictionary<string, Func<object>>(StringComparer.OrdinalIgnoreCase)
        {
            ["pcbserver"] = () => AltiumHelper.GetPcbServerObject(),
            ["schserver"] = () => AltiumHelper.GetSchServerObject(),
            ["client"] = () => DXP.GlobalVars.Client,
            ["workspace"] = () => DXP.GlobalVars.DXPWorkSpace,
            ["board"] = () => AltiumHelper.GetCurrentBoard(),
            ["project"] = () => AltiumHelper.GetCurrentProject()
        };

        public static string Run(Dictionary<string, object> args)
        {
            Log("sdk_invoke args: " + JsonCompact(args));
            DispatchResult r = MainThreadDispatcher.Invoke(() => (object)InvokeCore(args));
            string result = r.Success ? (r.Value as string) ?? SafeToString(r.Value) : r.Error;
            Log("sdk_invoke result: " + (result == null ? "null" : (result.Length > 500 ? result.Substring(0, 500) + "..." : result)));
            return result;
        }

        private static void Log(string message)
        {
            ServerLog.Write("SDK", message);
        }

        private static string JsonCompact(Dictionary<string, object> args)
        {
            try { return JToken.FromObject(args).ToString(Newtonsoft.Json.Formatting.None); }
            catch { return args == null ? "null" : args.Count + " keys"; }
        }

        private static string InvokeCore(Dictionary<string, object> args)
        {
            try
            {
                if (args == null) return "null";

                if (GetBool(args, "clearRefs"))
                {
                    int n;
                    lock (Sync) { n = Refs.Count; Refs.Clear(); RefOrder.Clear(); }
                    return "Refs cleared: " + n;
                }

                if (GetBool(args, "listRefs"))
                {
                    List<string> keys;
                    lock (Sync) { keys = Refs.Keys.ToList(); }
                    return JArray.FromObject(keys).ToString();
                }

                object target;
                bool callIsTarget = false;
                if (args.ContainsKey("root")) target = ResolveRoot(GetString(args, "root"));
                else if (args.ContainsKey("ref")) target = ResolveRef(GetString(args, "ref"));
                else if (args.ContainsKey("type")) target = ResolveType(GetString(args, "type"));
                else if (args.ContainsKey("value")) target = args["value"];
                else if (args.ContainsKey("call")) { target = ExecuteCallSpec(args["call"]); callIsTarget = true; }
                else return "sdk_invoke requires one of: root, ref, type, value, call";

                if (args.ContainsKey("path"))
                    target = NavigatePath(target, args["path"]);

                if (target == null)
                    return "null";

                if (args.ContainsKey("property"))
                    target = GetPropertyValue(target, GetString(args, "property"));

                if (args.ContainsKey("call") && !callIsTarget)
                    target = ExecuteCallSpec(args["call"]);
                else if (args.ContainsKey("method") && !callIsTarget)
                    target = InvokeInstance(target, GetString(args, "method"), GetArgList(args, "args"));

                string id = GetString(args, "id");
                if (!string.IsNullOrEmpty(id))
                {
                    lock (Sync) { StoreRef(id, target); }
                }

                return ToToken(target).ToString();
            }
            catch (Exception ex)
            {
                return "SDK call failed: " + Describe(ex);
            }
        }

        private static string Describe(Exception ex)
        {
            var e = ex;
            while (e is TargetInvocationException && e.InnerException != null)
                e = e.InnerException;
            return e.Message;
        }

        private static object ResolveRoot(string name)
        {
            if (string.IsNullOrEmpty(name))
                throw new InvalidOperationException("empty root name");
            if (Roots.TryGetValue(name, out Func<object> f))
                return f();
            throw new InvalidOperationException($"unknown root '{name}'; available: {string.Join(", ", Roots.Keys)}");
        }

        private static object ResolveRef(string id)
        {
            if (string.IsNullOrEmpty(id))
                throw new InvalidOperationException("empty ref id");
            lock (Sync)
            {
                if (Refs.TryGetValue(id, out object o))
                    return o;
            }
            throw new InvalidOperationException($"unknown ref '{id}' (use 'listRefs' to see stored ids)");
        }

        private static object ResolveTargetArg(object targetSpec)
        {
            if (targetSpec is string s)
            {
                lock (Sync)
                {
                    if (Refs.ContainsKey(s)) return Refs[s];
                }
                if (Roots.ContainsKey(s)) return ResolveRoot(s);
                return ResolveType(s);
            }
            if (targetSpec is Dictionary<string, object> d)
            {
                if (d.ContainsKey("root")) return ResolveRoot(GetString(d, "root"));
                if (d.ContainsKey("ref")) return ResolveRef(GetString(d, "ref"));
                if (d.ContainsKey("type")) return ResolveType(GetString(d, "type"));
                if (d.ContainsKey("value")) return d["value"];
            }
            return targetSpec;
        }

        private static object NavigatePath(object target, object path)
        {
            if (path is string single)
            {
                target = ApplyStep(target, single);
                return target;
            }
            foreach (object step in AsList(path))
                target = ApplyStep(target, step);
            return target;
        }

        private static object ApplyStep(object target, object step)
        {
            if (target == null)
                throw new InvalidOperationException("cannot navigate into null");
            if (step is string s)
            {
                try { return GetPropertyValue(target, s); }
                catch (InvalidOperationException)
                {
                    return InvokeInstance(target, s, new List<object>());
                }
            }
            if (step is Dictionary<string, object> d)
            {
                if (d.ContainsKey("property")) return GetPropertyValue(target, GetString(d, "property"));
                if (d.ContainsKey("method")) return InvokeInstance(target, GetString(d, "method"), GetArgList(d, "args"));
                if (d.ContainsKey("index")) return GetIndexed(target, Convert.ToInt32(d["index"], CultureInfo.InvariantCulture));
                if (d.ContainsKey("call")) return ExecuteCallSpec(d["call"]);
            }
            throw new InvalidOperationException("invalid path step: " + JObject.FromObject(step));
        }

        private static object GetIndexed(object target, int index)
        {
            if (target is Array arr)
            {
                if (index < 0 || index >= arr.Length)
                    throw new IndexOutOfRangeException($"index {index} out of range (length {arr.Length})");
                return arr.GetValue(index);
            }
            if (target is IList list)
            {
                if (index < 0 || index >= list.Count)
                    throw new IndexOutOfRangeException($"index {index} out of range (count {list.Count})");
                return list[index];
            }
            var prop = target.GetType().GetProperty("Item");
            if (prop != null)
                return prop.GetValue(target, new object[] { index });
            throw new InvalidOperationException($"object of type {target.GetType().FullName} is not indexable");
        }

        private static object GetPropertyValue(object target, string name)
        {
            Type type = target.GetType();
            PropertyInfo prop = null;
            try { prop = type.GetProperty(name); } catch (Exception ex) { Catch.Log(ex); }
            if (prop == null)
            {
                try
                {
                    foreach (Type itf in type.GetInterfaces())
                    {
                        prop = itf.GetProperty(name);
                        if (prop != null) break;
                    }
                }
                catch (Exception ex) { Catch.Log(ex); }
            }
            if (prop != null && prop.CanRead)
                return prop.GetValue(target, null);

            foreach (string mn in new[] { "GetState_" + name, "Internal_GetState_" + name })
            {
                List<object> converted;
                bool prepend;
                MethodInfo m = FindMethod(target, mn, new List<object>(), out converted, out prepend);
                if (m != null)
                {
                    if (prepend) return m.Invoke(null, converted.ToArray());
                    return m.Invoke(target, converted.ToArray());
                }
            }

            List<object> convertedPlain;
            bool prependPlain;
            MethodInfo plain = FindMethod(target, name, new List<object>(), out convertedPlain, out prependPlain);
            if (plain != null)
            {
                if (prependPlain) return plain.Invoke(null, convertedPlain.ToArray());
                return plain.Invoke(target, convertedPlain.ToArray());
            }

            throw new InvalidOperationException($"property '{name}' not found on {type.FullName}");
        }

        private static object InvokeInstance(object target, string name, List<object> args)
        {
            if (target == null)
                throw new InvalidOperationException($"cannot call '{name}' on null");
            List<object> converted;
            bool prepend;
            MethodInfo m = FindMethod(target, name, args, out converted, out prepend);
            if (m == null)
                throw new InvalidOperationException($"method '{name}' with {args.Count} arg(s) not found on {target.GetType().FullName}");
            if (prepend) return m.Invoke(null, converted.ToArray());
            return m.Invoke(target, converted.ToArray());
        }

        private static object InvokeStatic(Type type, string name, List<object> args)
        {
            foreach (MethodInfo m in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (!MatchNameAndArity(m, name, args.Count)) continue;
                try
                {
                    return m.Invoke(null, ConvertArgs(m, args).ToArray());
                }
                catch (TargetInvocationException) { throw; }
                catch (Exception) { }
            }
            throw new InvalidOperationException($"static method '{name}' with {args.Count} arg(s) not found on {type.FullName}");
        }

        private static object Construct(Type type, List<object> args)
        {
            foreach (ConstructorInfo c in type.GetConstructors())
            {
                if (c.GetParameters().Length != args.Count) continue;
                try
                {
                    return c.Invoke(ConvertArgs(c, args).ToArray());
                }
                catch (TargetInvocationException) { throw; }
                catch (Exception) { }
            }
            throw new InvalidOperationException($"no matching constructor for {type.FullName} with {args.Count} arg(s)");
        }

        private static object ExecuteCallSpec(object callSpec)
        {
            Dictionary<string, object> spec = AsDict(callSpec);
            if (spec == null)
                throw new InvalidOperationException("'call' must be an object { target/root/ref/type, method, args }");

            object target;
            if (spec.ContainsKey("target")) target = ResolveTargetArg(spec["target"]);
            else if (spec.ContainsKey("root")) target = ResolveRoot(GetString(spec, "root"));
            else if (spec.ContainsKey("ref")) target = ResolveRef(GetString(spec, "ref"));
            else if (spec.ContainsKey("type")) target = ResolveType(GetString(spec, "type"));
            else throw new InvalidOperationException("'call' requires 'target', 'root', 'ref' or 'type'");

            string method = GetString(spec, "method") ?? GetString(spec, "name");
            if (string.IsNullOrEmpty(method))
                throw new InvalidOperationException("'call' requires 'method'");
            List<object> args = GetArgList(spec, "args");

            if (target is Type tp)
            {
                if (method.Equals("ctor", StringComparison.OrdinalIgnoreCase))
                    return Construct(tp, args);
                return InvokeStatic(tp, method, args);
            }
            return InvokeInstance(target, method, args);
        }

        private static MethodInfo FindMethod(object target, string name, List<object> args, out List<object> converted, out bool prependTarget)
        {
            converted = null;
            prependTarget = false;
            EnsureIndex();
            var seen = new HashSet<string>();
            Type type = target.GetType();

            var candidates = new List<MethodInfo>();
            try
            {
                foreach (MethodInfo m in type.GetMethods())
                    if (MatchNameAndArity(m, name, args.Count) && seen.Add(m.ToString())) candidates.Add(m);
            }
            catch (Exception ex) { Catch.Log(ex); }

            try
            {
                foreach (Type itf in type.GetInterfaces())
                    foreach (MethodInfo m in itf.GetMethods())
                        if (MatchNameAndArity(m, name, args.Count) && seen.Add(m.ToString())) candidates.Add(m);
            }
            catch (Exception ex) { Catch.Log(ex); }

            if (_methods.TryGetValue(name.ToLowerInvariant(), out List<MethodInfo> fromIndex))
            {
                foreach (MethodInfo m in fromIndex)
                    if (MatchNameAndArity(m, name, args.Count) && seen.Add(m.ToString())) candidates.Add(m);
            }

            foreach (MethodInfo m in candidates)
            {
                try
                {
                    converted = ConvertArgs(m, args);
                    return m;
                }
                catch (Exception ex) { Catch.Log(ex); }
            }

            // Altium.SDK helper extension methods: static method whose first parameter
            // is the target object, e.g. ISch_ComponentHelper.GetState_SchDesignator(ISch_Component).
            if (_methods != null && _methods.TryGetValue(name.ToLowerInvariant(), out List<MethodInfo> extCandidates))
            {
                foreach (MethodInfo m in extCandidates)
                {
                    if (!m.IsStatic || !m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                    if (m.GetParameters().Length != args.Count + 1) continue;
                    if (!seen.Add(m.ToString())) continue;
                    try
                    {
                        var all = new List<object> { target };
                        all.AddRange(args);
                        converted = ConvertArgs(m, all);
                        prependTarget = true;
                        return m;
                    }
                    catch (Exception ex) { Catch.Log(ex); }
                }
            }
            return null;
        }

        private static bool MatchNameAndArity(MethodBase m, string name, int argCount)
        {
            if (!m.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return false;
            ParameterInfo[] ps = m.GetParameters();
            bool paramsArr = ps.Length > 0 && ps[ps.Length - 1].IsDefined(typeof(ParamArrayAttribute), false);
            if (paramsArr)
                return argCount >= ps.Length - 1;
            return argCount == ps.Length;
        }

        private static List<object> ConvertArgs(MethodBase m, List<object> args)
        {
            ParameterInfo[] ps = m.GetParameters();
            bool paramsArr = ps.Length > 0 && ps[ps.Length - 1].IsDefined(typeof(ParamArrayAttribute), false);
            int fixedCount = paramsArr ? ps.Length - 1 : ps.Length;
            if (args.Count < fixedCount)
                throw new ArgumentException($"too few arguments for {m.Name} (need {fixedCount}, got {args.Count})");

            var result = new List<object>(ps.Length);
            for (int i = 0; i < fixedCount; i++)
                result.Add(ConvertArg(args[i], ps[i].ParameterType));

            if (paramsArr)
            {
                Type elem = ps[ps.Length - 1].ParameterType.GetElementType();
                Array arr = Array.CreateInstance(elem, args.Count - fixedCount);
                for (int i = 0; i < arr.Length; i++)
                    arr.SetValue(ConvertArg(args[fixedCount + i], elem), i);
                result.Add(arr);
            }
            return result;
        }

        private static object ConvertArg(object arg, Type targetType)
        {
            if (arg == null)
                return null;

            if (arg is Dictionary<string, object> d)
            {
                if (d.ContainsKey("$ref")) return ResolveRef(GetString(d, "$ref"));
                if (d.ContainsKey("$call")) return ExecuteCallSpec(d["$call"]);
                if (d.ContainsKey("$type")) return ResolveType(GetString(d, "$type"));
                if (d.ContainsKey("$null")) return null;
            }

            if (arg is List<object> list && targetType.IsArray)
            {
                Type elem = targetType.GetElementType();
                Array arr = Array.CreateInstance(elem, list.Count);
                for (int i = 0; i < list.Count; i++)
                    arr.SetValue(ConvertArg(list[i], elem), i);
                return arr;
            }

            if (targetType == typeof(object))
                return arg;
            if (targetType == typeof(string))
            {
                if (arg is string str)
                    return str;
                if (arg is JToken jt)
                    return jt.ToString(Newtonsoft.Json.Formatting.None);
                if (arg is IDictionary || (arg is IEnumerable && !(arg is string)))
                    return JToken.FromObject(arg).ToString(Newtonsoft.Json.Formatting.None);
                return Convert.ToString(arg, CultureInfo.InvariantCulture);
            }
            if (targetType == typeof(Guid))
                return new Guid(arg.ToString());
            if (targetType.IsEnum)
            {
                if (arg is long l) return Enum.ToObject(targetType, l);
                if (arg is int i) return Enum.ToObject(targetType, i);
                return Enum.Parse(targetType, arg.ToString(), true);
            }
            if (arg.GetType() == targetType || targetType.IsInstanceOfType(arg))
                return arg;

            try
            {
                return Convert.ChangeType(arg, targetType, CultureInfo.InvariantCulture);
            }
            catch (Exception ex)
            {
                throw new ArgumentException($"cannot convert '{arg}' ({arg.GetType().Name}) to {targetType.FullName}: {ex.Message}");
            }
        }

        private static Type ResolveType(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException("empty type name");
            EnsureIndex();
            name = name.Trim();

            Type t = Type.GetType(name, false);
            if (t != null) return t;

            lock (Sync)
            {
                if (_typesByFull.TryGetValue(name, out t))
                    return t;
            }
            lock (Sync)
            {
                if (_typesBySimple.TryGetValue(name, out List<Type> matches))
                {
                    if (matches.Count == 1)
                        return matches[0];
                    throw new InvalidOperationException($"type '{name}' is ambiguous: {string.Join(", ", matches.Select(x => x.FullName))}");
                }
            }
            throw new InvalidOperationException($"type '{name}' not found in SDK assemblies");
        }

        private static void EnsureIndex()
        {
            if (_methods != null) return;
            lock (Sync)
            {
                if (_methods != null) return;

                var methods = new Dictionary<string, List<MethodInfo>>(StringComparer.OrdinalIgnoreCase);
                var typesBySimple = new Dictionary<string, List<Type>>(StringComparer.OrdinalIgnoreCase);
                var typesByFull = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);

                foreach (System.Reflection.Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string an = asm.GetName().Name ?? "";
                    if (!IsSdkAssembly(an)) continue;

                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch { continue; }

                    foreach (Type t in types)
                    {
                        if (!t.IsPublic && !t.IsNestedPublic) continue;
                        if (!typesBySimple.TryGetValue(t.Name, out List<Type> sl))
                        {
                            sl = new List<Type>();
                            typesBySimple[t.Name] = sl;
                        }
                        sl.Add(t);
                        if (!typesByFull.ContainsKey(t.FullName))
                            typesByFull[t.FullName] = t;

                        foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                            AddToIndex(methods, m.Name, m);
                    }
                }

                _methods = methods;
                _typesBySimple = typesBySimple;
                _typesByFull = typesByFull;
            }
        }

        private static bool IsSdkAssembly(string name)
        {
            string n = name.ToLowerInvariant();
            if (n == "pcb" || n == "sch" || n == "dxp" || n == "edp" || n == "altium.sdk")
                return true;
            if (n.Contains("altium") || n.Contains(".sdk"))
                return true;
            if (n == "ai.assistant" || n == "ai.assistant.controls")
                return true;
            return n.StartsWith("pcb") || n.StartsWith("sch") || n.StartsWith("dxp") || n.StartsWith("edp");
        }

        private static void AddToIndex(Dictionary<string, List<MethodInfo>> index, string name, MethodInfo m)
        {
            if (!index.TryGetValue(name, out List<MethodInfo> list))
            {
                list = new List<MethodInfo>();
                index[name] = list;
            }
            list.Add(m);
        }

        private static JToken ToToken(object value)
        {
            if (value == null) return JValue.CreateNull();
            Type type = value.GetType();
            if (type.FullName == "System.__ComObject")
            {
                // Generic COM RCW (e.g. DXP project/board objects): no reflection metadata,
                // ToString() is just "System.__ComObject" and navigation into it always fails,
                // so storing it as a ref would be a dead end for the caller.
                return new JObject
                {
                    ["__type"] = "System.__ComObject",
                    ["__info"] = "Generic COM object: it has no reflection metadata, cannot be inspected and was not stored as a ref. " +
                        "Call a more specific SDK method that returns a string/number/list/dictionary, or pass a concrete SDK type via 'type' / 'root'."
                };
            }
            if (type.IsEnum) return new JValue(value.ToString());
            if (value is bool) return new JValue((bool)value);
            if (value is string) return new JValue((string)value);
            if (value is DateTime) return new JValue((DateTime)value);
            if (value is Guid) return new JValue(value.ToString());
            if (type.IsPrimitive || value is decimal) return new JValue(value);
            if (value is IDictionary dict)
            {
                var o = new JObject();
                int n = 0;
                foreach (DictionaryEntry e in dict)
                {
                    if (n++ >= 100) { o["__truncated"] = true; break; }
                    o[e.Key.ToString()] = ToToken(e.Value);
                }
                return o;
            }
            if (value is IEnumerable enumerable)
            {
                var arr = new JArray();
                int n = 0;
                foreach (object item in enumerable)
                {
                    if (n++ >= 100) { arr.Add("...truncated (100 items)..."); break; }
                    arr.Add(ToToken(item));
                }
                return arr;
            }

            string id;
            lock (Sync) { id = "r" + (++_refCounter); StoreRef(id, value); }
            return new JObject
            {
                ["__type"] = type.FullName,
                ["__ref"] = id,
                ["__value"] = SafeToString(value)
            };
        }

        private static string SafeToString(object value)
        {
            try
            {
                string s = value.ToString();
                return string.IsNullOrEmpty(s) ? "" : (s.Length > 200 ? s.Substring(0, 200) : s);
            }
            catch
            {
                return "";
            }
        }

        private static Dictionary<string, object> AsDict(object value)
        {
            if (value is Dictionary<string, object> d) return d;
            if (value is JObject jo) return jo.ToObject<Dictionary<string, object>>();
            return null;
        }

        private static List<object> AsList(object value)
        {
            if (value == null) return new List<object>();
            if (value is List<object> l) return l;
            if (value is JArray ja) return ja.ToObject<List<object>>();
            if (value is object[] arr) return arr.ToList();
            if (value is IEnumerable en) return en.Cast<object>().ToList();
            return new List<object> { value };
        }

        private static List<object> GetArgList(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key))
                return new List<object>();
            return AsList(dict[key]);
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
                return null;
            return dict[key].ToString();
        }

        private static bool GetBool(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
                return false;
            if (dict[key] is bool b) return b;
            return bool.TryParse(dict[key].ToString(), out b) && b;
        }
    }
}
