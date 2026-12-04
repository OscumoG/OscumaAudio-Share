using System.Drawing;
using System.Windows.Forms;

namespace OscumaAudioShare;

// Shared presentation helpers; no capture, transport or authorization logic.
internal static class InterfaceStyle
{
    internal static readonly Color Background = Color.FromArgb(19, 17, 27);
    internal static readonly Color Surface = Color.FromArgb(32, 28, 44);
    internal static readonly Color Input = Color.FromArgb(43, 38, 58);
    internal static readonly Color Text = Color.FromArgb(248, 245, 255);
    internal static readonly Color Muted = Color.FromArgb(196, 186, 217);
    internal static readonly Color Accent = Color.FromArgb(115, 65, 179);
    internal static readonly Color AccentLight = Color.FromArgb(211, 184, 255);
    internal static readonly Color Border = Color.FromArgb(90, 78, 112);

    internal static FlowLayoutPanel Stack() => new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.TopDown, WrapContents = false,
        Margin = Padding.Empty
    };
    internal static Label Label(string value) => new()
    {
        Text = value, AutoSize = true, Margin = new Padding(3, 6, 3, 3)
    };
    internal static Label Note(string value) => new()
    {
        Text = value, AutoSize = true, ForeColor = Muted, Margin = new Padding(3, 3, 3, 7)
    };
    internal static Label Heading(string value, float size = 12) => new()
    {
        Text = value, AutoSize = true, Font = new Font("Segoe UI", size, FontStyle.Bold),
        ForeColor = AccentLight, Margin = new Padding(3, 1, 3, 3)
    };
    internal static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight, WrapContents = true,
            Margin = Padding.Empty
        };
        row.Controls.AddRange(controls);
        return row;
    }
    internal static TabControl Navigation()
    {
        var tabs = new TabControl
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty,
            DrawMode = TabDrawMode.OwnerDrawFixed, SizeMode = TabSizeMode.Fixed,
            ItemSize = new Size(132, 34), AccessibleName = "Secciones de OscumaAudio Share"
        };
        tabs.DrawItem += (_, e) =>
        {
            Rectangle bounds = tabs.GetTabRect(e.Index);
            bool selected = tabs.SelectedIndex == e.Index;
            using var brush = new SolidBrush(selected ? Accent : Surface);
            e.Graphics.FillRectangle(brush, bounds);
            TextRenderer.DrawText(e.Graphics, tabs.TabPages[e.Index].Text, tabs.Font, bounds,
                selected ? Color.White : Muted, TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (selected && tabs.Focused)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(bounds, -4, -4), Color.White, Accent);
        };
        return tabs;
    }
    internal static FlowLayoutPanel Page(TabControl tabs, string title)
    {
        var page = new TabPage(title) { BackColor = Background, ForeColor = Text, UseVisualStyleBackColor = false };
        var stack = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, BackColor = Background, ForeColor = Text, Padding = new Padding(12)
        };
        page.Controls.Add(stack);
        tabs.TabPages.Add(page);
        stack.ClientSizeChanged += (_, _) => FitPage(stack);
        return stack;
    }
    internal static FlowLayoutPanel Card(FlowLayoutPanel parent, string title, string description)
    {
        var card = Stack();
        card.BackColor = Surface; card.ForeColor = Text;
        card.Padding = new Padding(14);
        card.Margin = new Padding(0, 0, 0, 12);
        card.Controls.Add(Heading(title));
        card.Controls.Add(Note(description));
        parent.Controls.Add(card);
        return card;
    }
    internal static void FitSelectedPage(TabControl tabs)
    {
        if (tabs.SelectedTab?.Controls.Count > 0 && tabs.SelectedTab.Controls[0] is FlowLayoutPanel stack)
            FitPage(stack);
    }
    private static void FitPage(FlowLayoutPanel page)
    {
        // Reserve the scrollbar even when it isn't currently visible, so toggling
        // connection panels or monitor controls doesn't create a horizontal jump.
        int width = page.ClientSize.Width - page.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 4;
        if (width < 160) return;
        page.SuspendLayout();
        try
        {
            foreach (Control child in page.Controls)
                if (child is FlowLayoutPanel stack) FitStack(stack, width - stack.Margin.Horizontal);
        }
        finally { page.ResumeLayout(true); }
    }
    private static void FitStack(FlowLayoutPanel stack, int width)
    {
        width = Math.Max(80, width);
        stack.SuspendLayout();
        try
        {
            if (stack.MaximumSize.Width != width || stack.MinimumSize.Width != width)
            {
                stack.MinimumSize = Size.Empty;
                stack.MaximumSize = new Size(width, 0);
                stack.MinimumSize = new Size(width, 0);
                stack.Width = width;
            }
            foreach (Control child in stack.Controls)
            {
                int inner = Math.Max(60, width - stack.Padding.Horizontal - child.Margin.Horizontal);
                if (child is FlowLayoutPanel nested) FitStack(nested, inner);
                else if (child is System.Windows.Forms.Label or CheckBox or Button)
                    child.MaximumSize = new Size(inner, 0);
                else if (child is ComboBox or TextBox or TrackBar)
                    child.Width = inner;
            }
        }
        finally { stack.ResumeLayout(true); }
    }
    internal static void Apply(Control root)
    {
        if (root is Button button)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.BackColor = Input; button.ForeColor = Text;
            button.FlatAppearance.BorderColor = Border;
            button.FlatAppearance.MouseOverBackColor = Border;
            button.FlatAppearance.MouseDownBackColor = Surface;
            button.Padding = new Padding(8, 4, 8, 4);
            button.MinimumSize = new Size(0, 34);
            button.AutoSize = true;
        }
        else if (root is ComboBox combo)
        {
            combo.FlatStyle = FlatStyle.Flat; combo.BackColor = Input; combo.ForeColor = Text;
        }
        else if (root is TextBox or NumericUpDown)
        {
            root.BackColor = Input; root.ForeColor = Text;
        }
        else if (root is CheckBox check)
        {
            check.ForeColor = Text;
            check.Margin = new Padding(3, 9, 3, 6);
            check.AutoSize = true;
        }
        foreach (Control child in root.Controls) Apply(child);
    }
    internal static void Primary(Button button)
    {
        button.BackColor = Accent; button.ForeColor = Color.White;
        button.FlatAppearance.BorderColor = AccentLight;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(132, 83, 194);
        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(91, 48, 151);
    }
}
