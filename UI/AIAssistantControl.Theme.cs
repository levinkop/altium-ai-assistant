using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AI.Assistant.Controls
{
    public partial class AIAssistantControl
    {
        // Visual resources are defined in AIAssistantControl.xaml.
        // These accessors expose them to code-behind (single source of truth).

        private Brush BgBrush => (Brush)Resources["BgBrush"];
        private Brush InputBgBrush => (Brush)Resources["InputBgBrush"];
        private Brush InputBorderBrush => (Brush)Resources["InputBorderBrush"];
        private Brush TextBrush => (Brush)Resources["TextBrush"];
        private Brush PromptBrush => (Brush)Resources["PromptBrush"];
        private Brush PlaceholderBrush => (Brush)Resources["PlaceholderBrush"];
        private Brush DimBrush => (Brush)Resources["DimBrush"];
        private Brush HoverBrush => (Brush)Resources["HoverBrush"];
        private Brush ErrorBrush => (Brush)Resources["ErrorBrush"];
        private Brush OkBrush => (Brush)Resources["OkBrush"];
        private Brush UserBubbleBrush => (Brush)Resources["UserBubbleBrush"];
        private Brush UserTextBrush => (Brush)Resources["UserTextBrush"];
        private Brush TopBarBrush => (Brush)Resources["TopBarBrush"];
        private Brush TopBarBorderBrush => (Brush)Resources["TopBarBorderBrush"];
        private Brush ActiveTabBrush => (Brush)Resources["ActiveTabBrush"];
        private Brush SelectionBrushColor => (Brush)Resources["SelectionBrushColor"];
        private Brush PlanBrush => (Brush)Resources["PlanBrush"];

        private ControlTemplate PlainButtonTemplate => (ControlTemplate)Resources["PlainButtonTemplate"];
        private ControlTemplate LinkButtonTemplate => (ControlTemplate)Resources["LinkButtonTemplate"];
        private ControlTemplate AgentTextButtonTemplate => (ControlTemplate)Resources["AgentTextButtonTemplate"];
        private ControlTemplate YoutubeButtonTemplate => (ControlTemplate)Resources["YoutubeButtonTemplate"];
    }
}
