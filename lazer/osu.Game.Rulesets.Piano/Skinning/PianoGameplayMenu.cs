using System.Linq;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Testing;
using osu.Game.Graphics;
using osu.Game.Graphics.Backgrounds;
using osu.Game.Graphics.Containers;
using osu.Game.Localisation;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osu.Game.Screens.Play;
using osuTK;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Piano.Skinning;

internal static class PianoGameplayMenu
{
    // Style the host's controls in place so shortcuts, confirmations and the live stats stay native.
    public static bool Apply(Player player)
    {
        var pause = player.ChildrenOfType<PauseOverlay>().FirstOrDefault();
        var fail = player.ChildrenOfType<FailOverlay>().FirstOrDefault();
        if (pause?.IsLoaded != true || fail?.IsLoaded != true) return false;

        style(pause);
        style(fail);

        var footer = fail.FooterContent.ChildrenOfType<Box>().FirstOrDefault();
        if (footer != null)
            footer.Colour = new Color4(19, 26, 37, 255);
        return true;
    }

    private static void style(GameplayMenuOverlay menu)
    {
        var cyan = new Color4(97, 219, 240, 255);
        var title = menu.ChildrenOfType<OsuSpriteText>().FirstOrDefault(text => text.Text.Equals(menu.Header));
        if (title != null)
        {
            title.Colour = cyan;
            title.Font = OsuFont.GetFont(size: 38, weight: FontWeight.Bold);
            title.Anchor = title.Origin = Anchor.BottomCentre;
            title.Y = -22;
        }

        if (menu.Buttons.FirstOrDefault()?.Parent is FillFlowContainer<DialogButton> flow)
        {
            flow.Width = 0.65f;
            flow.Padding = new MarginPadding();
            flow.Spacing = new Vector2(0, 7);
        }

        var info = menu.ChildrenOfType<OsuTextFlowContainer>().FirstOrDefault();
        if (info != null)
        {
            info.Anchor = info.Origin = Anchor.TopCentre;
            info.Y = 18;
            info.Colour = new Color4(195, 215, 227, 255);
        }

        var backdrop = menu.ChildrenOfType<Box>().FirstOrDefault(box => box.Parent == menu);
        if (backdrop != null) backdrop.Colour = new Color4(7, 16, 24, 255);

        foreach (var button in menu.Buttons)
        {
            var (accent, icon) = button.Text.Equals(GameplayMenuOverlayStrings.Continue)
                ? (cyan, FontAwesome.Solid.Play)
                : button.Text.Equals(GameplayMenuOverlayStrings.Retry)
                    ? (new Color4(174, 145, 252, 255), FontAwesome.Solid.Redo)
                    : (new Color4(234, 88, 178, 255), FontAwesome.Solid.SignOutAlt);
            button.Height = 49;
            button.TextSize = 23;
            button.ButtonColour = accent;
            var pattern = button.ChildrenOfType<TrianglesV2>().FirstOrDefault();
            if (pattern?.Parent?.Parent is not Container surface) continue;
            pattern.Hide();
            surface.BorderThickness = 1.5f;
            surface.BorderColour = Color4.White;
            var fill = surface.Children.OfType<Box>().FirstOrDefault();
            if (fill != null)
                fill.Colour = ColourInfo.GradientHorizontal(new Color4(65, 75, 90, 255), new Color4(19, 26, 37, 255));
            surface.Add(new Box { Width = 6, RelativeSizeAxes = Axes.Y });
            surface.Add(new SpriteIcon
            {
                Icon = icon,
                Anchor = Anchor.CentreLeft, Origin = Anchor.CentreLeft, X = 22, Size = new Vector2(16)
            });
        }
    }
}
