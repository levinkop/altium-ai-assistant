using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace AI.Assistant.Controls
{
    public class AgentProfileInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
    }

    public class AgentSessionInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public List<SessionMessageInfo> Messages { get; set; } = new List<SessionMessageInfo>();
    }

    public class SessionMessageInfo
    {
        public string Kind { get; set; }
        public string Text { get; set; }
        public List<ChatAttachment> Attachments { get; set; }
    }

    public interface IAgentProviderSource
    {
        string ActiveAgentId { get; }
        string ActiveAgentName { get; }
        IList<AgentProfileInfo> Agents { get; }
        void SelectAgent(string id);
    }

    public interface IAgentModelSource
    {
        string ActiveModel { get; }
        Task<List<string>> ListModelsAsync(string agentId);
        void SelectModel(string agentId, string model);
    }

    public interface IAgentSessionSource
    {
        IList<AgentSessionInfo> Sessions { get; }
        string ActiveSessionId { get; }
        AgentSessionInfo CreateSession();
        void ActivateSession(string id);
        void CloseSession(string id);
        void ResetSession(string id);
        void SaveSessionDisplay(string id, string name, List<SessionMessageInfo> messages);
    }

    public static class AgentOutput
    {
        public const string Step = "@@STEP@@";
        public const string Result = "@@RESULT@@";
        public const string Answer = "@@ANSWER@@";
        public const string Final = "@@FINAL@@";
        public const string Plan = "@@PLAN@@";
        public const string Info = "@@INFO@@";
        public const string Error = "@@ERROR@@";
        public const string Reasoning = "@@REASONING@@";

        public static void Parse(string line, out string kind, out string text)
        {
            if (line == null)
            {
                kind = Answer;
                text = "";
                return;
            }
            if (line.StartsWith(Step, StringComparison.Ordinal)) { kind = Step; text = line.Substring(Step.Length); return; }
            if (line.StartsWith(Result, StringComparison.Ordinal)) { kind = Result; text = line.Substring(Result.Length); return; }
            if (line.StartsWith(Answer, StringComparison.Ordinal)) { kind = Answer; text = line.Substring(Answer.Length); return; }
            if (line.StartsWith(Final, StringComparison.Ordinal)) { kind = Final; text = line.Substring(Final.Length); return; }
            if (line.StartsWith(Plan, StringComparison.Ordinal)) { kind = Plan; text = line.Substring(Plan.Length); return; }
            if (line.StartsWith(Info, StringComparison.Ordinal)) { kind = Info; text = line.Substring(Info.Length); return; }
            if (line.StartsWith(Error, StringComparison.Ordinal)) { kind = Error; text = line.Substring(Error.Length); return; }
            if (line.StartsWith(Reasoning, StringComparison.Ordinal)) { kind = Reasoning; text = line.Substring(Reasoning.Length); return; }
            kind = Answer;
            text = line;
        }
    }
}
