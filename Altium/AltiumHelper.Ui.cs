using System;
using DXP;
using RT_ClientServerInterface;

namespace AI.Assistant
{
    public static partial class AltiumHelper
    {
        /// <summary>Executes any Altium Designer UI/server command by its ID and parameter string.</summary>
        public static string RunCommand(string cmdId, string cmdParams = "")
        {
            try
            {
                DXP.Utils.RunCommand(cmdId, cmdParams);
                return "Command '" + cmdId + "' executed successfully";
            }
            catch (Exception ex)
            {
                return "Error executing command '" + cmdId + "': " + ex.Message;
            }
        }

        /// <summary>Shows a message dialog inside Altium Designer.</summary>
        public static string ShowMessage(string text, string caption = "AI Assistant")
        {
            try
            {
                DXP.Utils.ShowInfo(text, caption);
                return "OK";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        /// <summary>Returns the currently focused server document view (or null).</summary>
        private static RT_ClientServerInterface.IServerDocumentView GetCurrentView()
        {
            try { return GlobalVars.Client.GetCurrentView(); }
            catch (Exception ex) { LogCatch("GetCurrentView", ex); return null; }
        }

        /// <summary>Runs a UI command against the current view when available.</summary>
        private static void RunOnView(string cmdId, string cmdParams)
        {
            RT_ClientServerInterface.IServerDocumentView view = GetCurrentView();
            if (view != null)
                DXP.Utils.RunCommand(cmdId, cmdParams, view);
            else
                DXP.Utils.RunCommand(cmdId, cmdParams);
        }
    }
}
