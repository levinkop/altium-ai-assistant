using System;
using System.Reflection;

namespace AI.Assistant
{
    internal static class AgentStatus
    {
        private const string Message = "AI Assistant: agent is working...";
        private static int _active;
        private static string _previous;

        private static object Gui()
        {
            var client = DXP.GlobalVars.Client;
            return client.GetType().InvokeMember("GetGUIManager", BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance, null, client, null);
        }

        private static object Call(object target, string name, params object[] args)
        {
            return target.GetType().InvokeMember(name, BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance, null, target, args);
        }

        internal static void Begin()
        {
            MainThreadDispatcher.Invoke(() =>
            {
                try
                {
                    if (_active++ == 0)
                    {
                        var gui = Gui();
                        _previous = Call(gui, "StatusBar_GetState", 0) as string;
                        Call(gui, "StatusBar_SetState", 0, Message);
                    }
                }
                catch (Exception ex) { Catch.Log("AgentStatus.Begin", ex); }
                return null;
            });
        }

        internal static void End()
        {
            MainThreadDispatcher.Invoke(() =>
            {
                try
                {
                    if (_active > 0 && --_active == 0)
                    {
                        var gui = Gui();
                        if (string.Equals(Call(gui, "StatusBar_GetState", 0) as string, Message, StringComparison.Ordinal))
                            Call(gui, "StatusBar_SetState", 0, _previous ?? "");
                        _previous = null;
                    }
                }
                catch (Exception ex) { Catch.Log("AgentStatus.End", ex); }
                return null;
            });
        }
    }
}
