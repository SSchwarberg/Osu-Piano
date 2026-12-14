using System.Collections.Generic;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Piano;

internal partial class PianoSettingsAccordion : FillFlowContainer
{
    private readonly List<(Header Button, FillFlowContainer Body)> sections = [];

    private readonly PianoSongBrowser browser = new();

    public PianoSettingsAccordion()
    {
        RelativeSizeAxes = Axes.X;
        AutoSizeAxes = Axes.Y;
        Direction = FillDirection.Vertical;
        Spacing = new Vector2(0, 5);
        addSection("Songs", new Color4(108, 217, 223, 255), browser);
        addSection("Import song", new Color4(108, 217, 223, 255), new PianoFolderDrop());
        addSection("Keyboard profiles", new Color4(193, 165, 248, 255), new PianoSettings { Embedded = true });
        addSection("Sound", new Color4(242, 191, 121, 255), new PianoStrikeVolume());
        addSection("Online & updates", new Color4(136, 218, 176, 255), new PianoOnlineSettings());
        select(-1);
    }

    private void addSection(string title, Color4 accent, params Drawable[] controls)
    {
        int index = sections.Count;
        var body = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Direction = FillDirection.Vertical,
            Padding = new MarginPadding { Horizontal = 8, Bottom = 8 }, Spacing = new Vector2(0, 6),
            Children = controls
        };
        var header = new Header(title, accent) { Action = () => select(body.Alpha > 0 ? -1 : index) };
        Add(header);
        Add(body);
        sections.Add((header, body));
    }

    private void select(int index)
    {
        if (index == 0) browser.Open();
        for (int i = 0; i < sections.Count; i++)
        {
            var (button, body) = sections[i];
            bool open = i == index;
            button.SetExpanded(open);
            if (button.Title == "Keyboard profiles") button.Text = open ? "Keyboard profiles" : $"Keyboard profiles   ·   {PianoProfiles.Current.Selected.Name}";
            if (open) body.Show();
            else body.Hide();
        }
    }

    private partial class Header : OsuButton
    {
        public string Title { get; }
        private readonly SpriteIcon chevron;
        public Header(string title, Color4 accent)
        {
            RelativeSizeAxes = Axes.X;
            Height = 39;
            Title = title;
            Text = title;
            SpriteText.Anchor = SpriteText.Origin = Anchor.CentreLeft;
            SpriteText.X = 15;
            SpriteText.Colour = accent;
            Add(new Box { RelativeSizeAxes = Axes.Y, Width = 3, Colour = accent });
            Add(chevron = new SpriteIcon { Anchor = Anchor.CentreRight, Origin = Anchor.CentreRight,
                X = -13, Size = new Vector2(12), Colour = accent });
        }

        public void SetExpanded(bool open)
        {
            BackgroundColour = open ? new Color4(66, 58, 83, 255) : new Color4(47, 43, 56, 255);
            chevron.Icon = open ? FontAwesome.Solid.ChevronDown : FontAwesome.Solid.ChevronRight;
        }

        protected override SpriteText CreateText() => new TruncatingSpriteText { RelativeSizeAxes = Axes.X, Padding = new MarginPadding { Right = 42 }, Font = OsuFont.GetFont(size: 17, weight: FontWeight.SemiBold) };
    }
}
