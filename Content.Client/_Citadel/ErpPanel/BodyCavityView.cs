using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Maths;

namespace Content.Client._Citadel.ErpPanel;

/// <summary>
/// Draws two vessel outlines and fills them from the bottom by current volume.
/// </summary>
public sealed class BodyCavityView : Control
{
    public float VaginaFill;
    public float AnusFill;
    public Color VaginaColor = Color.FromHex("#D06486");
    public Color AnusColor = Color.FromHex("#C4A484");
    public bool ShowVagina = true;

    public BodyCavityView()
    {
        MinSize = new Vector2(220, 180);
        HorizontalExpand = true;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var box = PixelSizeBox;
        var left = ShowVagina ? box.Left + 24 : box.Left + box.Width / 2f - 28;
        if (ShowVagina)
            DrawVessel(handle, new UIBox2(left, box.Top + 16, left + 56, box.Bottom - 16), VaginaFill, VaginaColor);

        var right = ShowVagina ? box.Right - 80 : left;
        DrawVessel(handle, new UIBox2(right, box.Top + 16, right + 56, box.Bottom - 16), AnusFill, AnusColor);
    }

    private static void DrawVessel(DrawingHandleScreen handle, UIBox2 box, float fill, Color color)
    {
        handle.DrawRect(box, Color.FromHex("#1A1418"));
        handle.DrawRect(box, Color.FromHex("#6C465A"), filled: false);

        fill = Math.Clamp(fill, 0f, 1f);
        if (fill <= 0f)
            return;

        var height = box.Height * fill;
        var liquid = new UIBox2(box.Left + 2, box.Bottom - 2 - height, box.Right - 2, box.Bottom - 2);
        var liquidColor = color.A <= 0f ? Color.White : color;
        handle.DrawRect(liquid, liquidColor.WithAlpha(0.85f));
    }
}
