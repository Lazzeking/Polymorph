using System;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Polymorph;

public interface IPolymorphChoices
{
    bool HasAlternatives { get; }

    // True once the choice can no longer change, such as a quern that has started grinding.
    bool Locked { get; }

    // What the button says on hover while it is locked.
    string LockedLangKey => "polymorph:result-locked";

    // Each source gives one of these two; each one's default calls the other. A source compiled against 3.0.0 gives the
    // second, and the button calls the first, which then reaches it.
    void ToggleChoices(ChoiceAnchor anchor)
    {
#pragma warning disable CS0618
        ToggleChoices(anchor.X, anchor.Y, anchor.Width, anchor.Height);
#pragma warning restore CS0618
    }

    [Obsolete("Implement ToggleChoices(ChoiceAnchor) instead.")]
    void ToggleChoices(double renderX, double renderY, double outerWidth, double outerHeight)
    {
        ToggleChoices(new ChoiceAnchor(renderX, renderY, outerWidth, outerHeight));
    }
}

public sealed class PolymorphChoiceButton : GuiElementTextButton
{
    public const double SizeRatio = 0.75;

    private static readonly Vec4f Normal = new(1, 1, 1, 1);
    private static readonly Vec4f Dimmed = new(1, 1, 1, 0.35f);

    private readonly IPolymorphChoices _choices;
    private readonly PolymorphMod? _mod;
    private GuiElementHoverText? _hover;
    private bool? _hoverLocked;

    public PolymorphChoiceButton(ICoreClientAPI capi, ElementBounds bounds, IPolymorphChoices choices)
        : base(capi, "", CairoFont.WhiteSmallText(), CairoFont.WhiteSmallText(), () => true, bounds, EnumButtonStyle.Normal)
    {
        _choices = choices;
        _mod = PolymorphMod.Of(capi);
    }

    // Adds the button and its hover text, which only shows while the button does.
    public static PolymorphChoiceButton AddTo(GuiComposer composer, ICoreClientAPI capi, ElementBounds bounds, IPolymorphChoices choices)
    {
        var button = new PolymorphChoiceButton(capi, bounds, choices);
        composer.AddInteractiveElement(button, "polymorphChoices");
        composer.AddHoverText(Lang.Get("polymorph:change-result"), CairoFont.WhiteSmallText(), 200, bounds.FlatCopy(), "polymorphChoicesHover");
        button._hover = composer.GetHoverText("polymorphChoicesHover");
        button._hover?.SetAutoWidth(true);
        return button;
    }

    // Opens the result panel as a click on the button would, for example when the server asks for a choice.
    public void OpenChoices()
    {
        if (Clickable)
        {
            _choices.ToggleChoices(ChoiceAnchor.Of(Bounds));
        }
    }

    // The progress arrow between an input and an output slot ends about 32 below the top of the slots.
    private const double BelowArrow = 34;

    // Shifts a button between two slots left of center, clear of the arrow head.
    private const double LeftOfCenter = 10;

    // Centered between the two slots, just under the progress arrow. It reaches into the window's bottom padding
    // without being a child of the padded panel, so the window keeps its vanilla size.
    public static ElementBounds BoundsBetween(ElementBounds input, ElementBounds output)
    {
        double size = (output.fixedHeight > 0 ? output.fixedHeight : 48) * SizeRatio;
        ElementBounds bounds = ElementBounds.FixedSize(size, size);
        bounds.Alignment = output.Alignment;
        bounds.ParentBounds = output.ParentBounds;
        bounds.fixedX = (input.fixedX + input.fixedWidth + output.fixedX - size) / 2 - LeftOfCenter;
        bounds.fixedY = output.fixedY + BelowArrow;
        return bounds;
    }

    public static ElementBounds BoundsBeside(ElementBounds slot)
    {
        double slotSize = slot.fixedHeight > 0 ? slot.fixedHeight : 32;
        double size = slotSize * SizeRatio;
        ElementBounds bounds = ElementBounds.FixedSize(size, size);
        bounds.Alignment = slot.Alignment;
        bounds.ParentBounds = slot.ParentBounds;
        bounds.fixedX = slot.fixedX + slot.fixedWidth + 4;
        bounds.fixedY = slot.fixedY + (slotSize - size) / 2;
        return bounds;
    }

    private bool Clickable => _choices.HasAlternatives && !_choices.Locked;

    public override void RenderInteractiveElements(float deltaTime)
    {
        bool visible = _choices.HasAlternatives;
        UpdateHover(visible);
        if (!visible)
        {
            return;
        }

        base.RenderInteractiveElements(deltaTime);
        LoadedTexture? icon = _mod?.Icon;
        if (icon == null)
        {
            return;
        }

        double inset = Bounds.OuterWidth * 0.22;
        api.Render.Render2DTexture(
            icon.TextureId,
            (float)(Bounds.renderX + inset),
            (float)(Bounds.renderY + inset),
            (float)(Bounds.OuterWidth - inset * 2),
            (float)(Bounds.OuterHeight - inset * 2),
            120,
            _choices.Locked ? Dimmed : Normal);
    }

    private void UpdateHover(bool visible)
    {
        if (_hover == null)
        {
            return;
        }

        _hover.SetAutoDisplay(visible);
        bool locked = visible && _choices.Locked;
        if (_hoverLocked != locked)
        {
            _hoverLocked = locked;
            _hover.SetNewText(Lang.Get(locked ? _choices.LockedLangKey : "polymorph:change-result"));
        }
    }

    public override bool IsPositionInside(int posX, int posY)
    {
        return Clickable && base.IsPositionInside(posX, posY);
    }

    public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
    {
        if (!Clickable)
        {
            return;
        }

        base.OnMouseDownOnElement(api, args);
        args.Handled = true;
        _choices.ToggleChoices(ChoiceAnchor.Of(Bounds));
    }

    public override string? MouseOverCursor => Clickable ? "link" : null;
}
