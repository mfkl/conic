using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;
using static Conic.Win32.Constants;

namespace Conic.Win32;

/// <summary>An item of a <see cref="MenuBar"/>: a submenu, a separator (empty text) or a command id.</summary>
public sealed record MenuItem(string Text, int Id = 0, IReadOnlyList<MenuItem>? Items = null, string? Shortcut = null);

/// <summary>A window's menu bar, built from <see cref="MenuItem"/>s.</summary>
public sealed unsafe class MenuBar
{
    private readonly Dictionary<nint, List<int>> _popupItems = [];

    public MenuBar(IReadOnlyList<MenuItem> items, bool popup = false)
    {
        Handle = popup ? CreatePopupMenu() : CreateMenu();
        Append(Handle, items);
    }

    public HMENU Handle { get; }

    // A popup menu: the chosen command id, or 0.
    public int Show(Window owner, int x, int y) =>
        TrackPopupMenuEx(Handle, TPM_RETURNCMD | TPM_RIGHTBUTTON, x, y, owner.Handle, null);

    public void Destroy() => DestroyMenu(Handle);

    public void AttachTo(Window window) => SetMenu(window.Handle, Handle);

    /// <summary>Takes the menu bar off the window (full screen) without destroying it.</summary>
    public static void DetachFrom(Window window) => SetMenu(window.Handle, HMENU.NULL);

    /// <summary>The command ids of a popup menu (the one about to open in WM_INITMENUPOPUP).</summary>
    public IReadOnlyList<int> ItemsOf(HMENU popup) => _popupItems.TryGetValue((nint)popup, out List<int>? ids) ? ids : [];

    public void SetEnabled(int id, bool enabled) =>
        EnableMenuItem(Handle, (uint)id, MF_BYCOMMAND | (enabled ? MF_ENABLED : MF_GRAYED));

    public void SetChecked(int id, bool isChecked) =>
        CheckMenuItem(Handle, (uint)id, MF_BYCOMMAND | (isChecked ? MF_CHECKED : MF_UNCHECKED));

    /// <summary>Changes an item's text and shortcut (shown right-aligned after a tab).</summary>
    public void SetText(int id, string text, string? shortcut)
    {
        fixed (char* label = Label(text, shortcut))
            ModifyMenuW(Handle, (uint)id, MF_BYCOMMAND | MF_STRING, (nuint)id, label);
    }

    private void Append(HMENU menu, IReadOnlyList<MenuItem> items)
    {
        List<int> ids = [];
        _popupItems[(nint)menu] = ids;
        foreach (MenuItem item in items)
        {
            if (item.Items is not null)
            {
                HMENU popup = CreatePopupMenu();
                Append(popup, item.Items);
                fixed (char* text = item.Text)
                    AppendMenuW(menu, MF_POPUP | MF_STRING, (nuint)(nint)popup, text);
            }
            else if (item.Text.Length == 0)
            {
                AppendMenuW(menu, MF_SEPARATOR, 0, null);
            }
            else
            {
                ids.Add(item.Id);
                fixed (char* text = Label(item.Text, item.Shortcut))
                    AppendMenuW(menu, MF_STRING, (nuint)item.Id, text);
            }
        }
    }

    private static string Label(string text, string? shortcut) =>
        string.IsNullOrEmpty(shortcut) ? text : $"{text}\t{shortcut}";
}
