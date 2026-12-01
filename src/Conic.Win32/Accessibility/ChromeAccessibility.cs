using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using TerraFX.Interop.Windows;

namespace Conic.Win32.Accessibility;

public enum AccessibleRole { Button, Slider }

/// <summary>One control of drawn chrome as UI Automation shows it; bounds in screen pixels.</summary>
public sealed record AccessibleElement(
    string Id,
    string Name,
    AccessibleRole Role,
    RECT Bounds,
    bool IsEnabled,
    double Value = 0,
    double Maximum = 100);

/// <summary>
/// Chrome Conic draws itself (the control bar), described for screen
/// readers. UI Automation may ask from another thread: the elements are a
/// snapshot the chrome replaces when it draws, and the actions run on the
/// UI thread.
/// </summary>
public interface IAccessibleChrome
{
    HWND Handle { get; }

    string Name { get; }

    RECT Bounds { get; }

    IReadOnlyList<AccessibleElement> Elements { get; }

    void Invoke(string id);

    void SetValue(string id, double value);
}

/// <summary>The chrome's root element: a tool bar of buttons and sliders.</summary>
[GeneratedComClass]
public sealed unsafe partial class ChromeAccessibilityRoot : IRawElementProviderSimple, IRawElementProviderFragment, IRawElementProviderFragmentRoot
{
    internal static readonly StrategyBasedComWrappers Wrappers = new();
    private readonly IAccessibleChrome _chrome;
    private readonly Dictionary<string, ChromeAccessibilityElement> _elements = [];
    private readonly Lock _gate = new();
    private nint _simple;

    public ChromeAccessibilityRoot(IAccessibleChrome chrome) => _chrome = chrome;

    /// <summary>The IRawElementProviderSimple pointer WM_GETOBJECT returns; held for the window's life.</summary>
    public nint Provider => _simple != 0 ? _simple : _simple = Pointer(this, typeof(IRawElementProviderSimple).GUID);

    internal IAccessibleChrome Chrome => _chrome;

    internal ChromeAccessibilityElement? Element(int index)
    {
        IReadOnlyList<AccessibleElement> elements = _chrome.Elements;
        if (index < 0 || index >= elements.Count) return null;
        string id = elements[index].Id;
        lock (_gate)
        {
            if (!_elements.TryGetValue(id, out ChromeAccessibilityElement? element))
                _elements[id] = element = new ChromeAccessibilityElement(this, id, _elements.Count + 1);
            return element;
        }
    }

    internal static nint Pointer(object instance, Guid interfaceId)
    {
        nint unknown = Wrappers.GetOrCreateComInterfaceForObject(instance, CreateComInterfaceFlags.None);
        Marshal.QueryInterface(unknown, in interfaceId, out nint pointer);
        Marshal.Release(unknown);
        return pointer;
    }

    public int GetProviderOptions(int* options)
    {
        *options = Uia.ServerSideProvider | Uia.UseComThreading;
        return Uia.S_OK;
    }

    public int GetPatternProvider(int patternId, nint* pattern)
    {
        *pattern = 0;
        return Uia.S_OK;
    }

    public int GetPropertyValue(int propertyId, ComVariant* value)
    {
        *value = propertyId switch
        {
            Uia.ControlTypePropertyId => ComVariant.Create(Uia.ToolBarControlTypeId),
            Uia.NamePropertyId => ComVariant.Create(_chrome.Name),
            Uia.IsKeyboardFocusablePropertyId => ComVariant.Create(false),
            _ => default,
        };
        return Uia.S_OK;
    }

    public int GetHostRawElementProvider(nint* provider) => Uia.UiaHostProviderFromHwnd((nint)_chrome.Handle, provider);

    public int Navigate(NavigateDirection direction, nint* fragment)
    {
        int count = _chrome.Elements.Count;
        ChromeAccessibilityElement? target = direction switch
        {
            NavigateDirection.FirstChild => Element(0),
            NavigateDirection.LastChild => Element(count - 1),
            _ => null,
        };
        *fragment = target is null ? 0 : Pointer(target, typeof(IRawElementProviderFragment).GUID);
        return Uia.S_OK;
    }

    public int GetRuntimeId(nint* runtimeId)
    {
        // The window's host provider gives the root's.
        *runtimeId = 0;
        return Uia.S_OK;
    }

    public int GetBoundingRectangle(UiaRect* bounds)
    {
        *bounds = ToUia(_chrome.Bounds);
        return Uia.S_OK;
    }

    public int GetEmbeddedFragmentRoots(nint* roots)
    {
        *roots = 0;
        return Uia.S_OK;
    }

    public int SetFocus() => Uia.S_OK;

    public int GetFragmentRoot(nint* root)
    {
        *root = Pointer(this, typeof(IRawElementProviderFragmentRoot).GUID);
        return Uia.S_OK;
    }

    public int ElementProviderFromPoint(double x, double y, nint* fragment)
    {
        IReadOnlyList<AccessibleElement> elements = _chrome.Elements;
        for (int index = 0; index < elements.Count; index++)
        {
            RECT bounds = elements[index].Bounds;
            if (x >= bounds.left && x < bounds.right && y >= bounds.top && y < bounds.bottom && Element(index) is { } element)
            {
                *fragment = Pointer(element, typeof(IRawElementProviderFragment).GUID);
                return Uia.S_OK;
            }
        }
        *fragment = Pointer(this, typeof(IRawElementProviderFragment).GUID);
        return Uia.S_OK;
    }

    public int GetFocus(nint* fragment)
    {
        *fragment = 0;
        return Uia.S_OK;
    }

    internal static UiaRect ToUia(RECT bounds) => new()
    {
        Left = bounds.left,
        Top = bounds.top,
        Width = bounds.right - bounds.left,
        Height = bounds.bottom - bounds.top,
    };
}

/// <summary>A button or slider of the chrome, found by its id in the latest snapshot.</summary>
[GeneratedComClass]
public sealed unsafe partial class ChromeAccessibilityElement : IRawElementProviderSimple, IRawElementProviderFragment, IInvokeProvider, IRangeValueProvider
{
    private readonly ChromeAccessibilityRoot _root;
    private readonly string _id;
    private readonly int _runtimeIndex;

    internal ChromeAccessibilityElement(ChromeAccessibilityRoot root, string id, int runtimeIndex)
    {
        _root = root;
        _id = id;
        _runtimeIndex = runtimeIndex;
    }

    private (AccessibleElement? Element, int Index) Current()
    {
        IReadOnlyList<AccessibleElement> elements = _root.Chrome.Elements;
        for (int index = 0; index < elements.Count; index++)
            if (elements[index].Id == _id)
                return (elements[index], index);
        return (null, -1);
    }

    public int GetProviderOptions(int* options)
    {
        *options = Uia.ServerSideProvider | Uia.UseComThreading;
        return Uia.S_OK;
    }

    public int GetPatternProvider(int patternId, nint* pattern)
    {
        AccessibleElement? element = Current().Element;
        bool supported = element is not null && (patternId == Uia.InvokePatternId && element.Role == AccessibleRole.Button
            || patternId == Uia.RangeValuePatternId && element.Role == AccessibleRole.Slider);
        *pattern = supported ? ChromeAccessibilityRoot.Wrappers.GetOrCreateComInterfaceForObject(this, CreateComInterfaceFlags.None) : 0;
        return Uia.S_OK;
    }

    public int GetPropertyValue(int propertyId, ComVariant* value)
    {
        if (Current().Element is not { } element)
            return Uia.UIA_E_ELEMENTNOTAVAILABLE;
        *value = propertyId switch
        {
            Uia.ControlTypePropertyId => ComVariant.Create(element.Role == AccessibleRole.Button ? Uia.ButtonControlTypeId : Uia.SliderControlTypeId),
            Uia.NamePropertyId => ComVariant.Create(element.Name),
            Uia.AutomationIdPropertyId => ComVariant.Create(element.Id),
            Uia.IsEnabledPropertyId => ComVariant.Create(element.IsEnabled),
            Uia.IsKeyboardFocusablePropertyId => ComVariant.Create(false),
            Uia.IsOffscreenPropertyId => ComVariant.Create(false),
            _ => default,
        };
        return Uia.S_OK;
    }

    public int GetHostRawElementProvider(nint* provider)
    {
        *provider = 0;
        return Uia.S_OK;
    }

    public int Navigate(NavigateDirection direction, nint* fragment)
    {
        int index = Current().Index;
        object? target = direction switch
        {
            NavigateDirection.Parent => _root,
            NavigateDirection.NextSibling when index >= 0 => _root.Element(index + 1),
            NavigateDirection.PreviousSibling when index > 0 => _root.Element(index - 1),
            _ => null,
        };
        *fragment = target is null ? 0 : ChromeAccessibilityRoot.Pointer(target, typeof(IRawElementProviderFragment).GUID);
        return Uia.S_OK;
    }

    public int GetRuntimeId(nint* runtimeId)
    {
        const ushort VT_I4 = 3;
        nint array = Uia.SafeArrayCreateVector(VT_I4, 0, 2);
        int[] values = [Uia.AppendRuntimeId, _runtimeIndex];
        for (int index = 0; index < values.Length; index++)
        {
            int value = values[index];
            Uia.SafeArrayPutElement(array, &index, &value);
        }
        *runtimeId = array;
        return Uia.S_OK;
    }

    public int GetBoundingRectangle(UiaRect* bounds)
    {
        if (Current().Element is not { } element)
            return Uia.UIA_E_ELEMENTNOTAVAILABLE;
        *bounds = ChromeAccessibilityRoot.ToUia(element.Bounds);
        return Uia.S_OK;
    }

    public int GetEmbeddedFragmentRoots(nint* roots)
    {
        *roots = 0;
        return Uia.S_OK;
    }

    public int SetFocus() => Uia.S_OK;

    public int GetFragmentRoot(nint* root)
    {
        *root = ChromeAccessibilityRoot.Pointer(_root, typeof(IRawElementProviderFragmentRoot).GUID);
        return Uia.S_OK;
    }

    public int Invoke()
    {
        if (Current().Element is not { } element) return Uia.UIA_E_ELEMENTNOTAVAILABLE;
        if (!element.IsEnabled) return Uia.UIA_E_ELEMENTNOTENABLED;
        UiThread.Instance.Post(() => _root.Chrome.Invoke(_id));
        return Uia.S_OK;
    }

    public int SetValue(double value)
    {
        if (Current().Element is not { } element) return Uia.UIA_E_ELEMENTNOTAVAILABLE;
        if (!element.IsEnabled) return Uia.UIA_E_ELEMENTNOTENABLED;
        if (!double.IsFinite(value) || value < 0 || value > element.Maximum) return Uia.E_INVALIDARG;
        UiThread.Instance.Post(() => _root.Chrome.SetValue(_id, value));
        return Uia.S_OK;
    }

    public int GetValue(double* value)
    {
        *value = Current().Element?.Value ?? 0;
        return Uia.S_OK;
    }

    public int GetIsReadOnly(int* readOnly)
    {
        *readOnly = Current().Element is { IsEnabled: true } ? 0 : 1;
        return Uia.S_OK;
    }

    public int GetMaximum(double* maximum)
    {
        *maximum = Current().Element?.Maximum ?? 100;
        return Uia.S_OK;
    }

    public int GetMinimum(double* minimum)
    {
        *minimum = 0;
        return Uia.S_OK;
    }

    public int GetLargeChange(double* change)
    {
        *change = (Current().Element?.Maximum ?? 100) / 10;
        return Uia.S_OK;
    }

    public int GetSmallChange(double* change)
    {
        *change = (Current().Element?.Maximum ?? 100) / 100;
        return Uia.S_OK;
    }
}
