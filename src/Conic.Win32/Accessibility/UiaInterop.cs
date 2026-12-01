using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Conic.Win32.Accessibility;

// UI Automation's provider interfaces (uiautomationcore.h), in their vtable
// order, through the COM source generator, which Native AOT supports.
// UI Automation is in Windows 7 and later.

[StructLayout(LayoutKind.Sequential)]
public struct UiaRect
{
    public double Left, Top, Width, Height;
}

public enum NavigateDirection
{
    Parent = 0,
    NextSibling = 1,
    PreviousSibling = 2,
    FirstChild = 3,
    LastChild = 4,
}

[GeneratedComInterface]
[Guid("d6dd68d1-86fd-4332-8666-9abedea2d24c")]
public unsafe partial interface IRawElementProviderSimple
{
    [PreserveSig] int GetProviderOptions(int* options);
    [PreserveSig] int GetPatternProvider(int patternId, nint* pattern);
    [PreserveSig] int GetPropertyValue(int propertyId, ComVariant* value);
    [PreserveSig] int GetHostRawElementProvider(nint* provider);
}

[GeneratedComInterface]
[Guid("f7063da8-8359-439c-9297-bbc5299a7d87")]
public unsafe partial interface IRawElementProviderFragment
{
    [PreserveSig] int Navigate(NavigateDirection direction, nint* fragment);
    [PreserveSig] int GetRuntimeId(nint* runtimeId);
    [PreserveSig] int GetBoundingRectangle(UiaRect* bounds);
    [PreserveSig] int GetEmbeddedFragmentRoots(nint* roots);
    [PreserveSig] int SetFocus();
    [PreserveSig] int GetFragmentRoot(nint* root);
}

[GeneratedComInterface]
[Guid("620ce2a5-ab8f-40a9-86cb-de3c75599b58")]
public unsafe partial interface IRawElementProviderFragmentRoot
{
    [PreserveSig] int ElementProviderFromPoint(double x, double y, nint* fragment);
    [PreserveSig] int GetFocus(nint* fragment);
}

[GeneratedComInterface]
[Guid("54fcb24b-e18e-47a2-b4d3-eccbe77599a2")]
public partial interface IInvokeProvider
{
    [PreserveSig] int Invoke();
}

[GeneratedComInterface]
[Guid("36dc7aef-33e6-4691-afe1-2be7274b3d33")]
public unsafe partial interface IRangeValueProvider
{
    [PreserveSig] int SetValue(double value);
    [PreserveSig] int GetValue(double* value);
    [PreserveSig] int GetIsReadOnly(int* readOnly);
    [PreserveSig] int GetMaximum(double* maximum);
    [PreserveSig] int GetMinimum(double* minimum);
    [PreserveSig] int GetLargeChange(double* change);
    [PreserveSig] int GetSmallChange(double* change);
}

internal static unsafe partial class Uia
{
    public const int RootObjectId = -25;
    public const int AppendRuntimeId = 3;

    public const int ServerSideProvider = 0x1;
    public const int UseComThreading = 0x20;

    public const int InvokePatternId = 10000;
    public const int RangeValuePatternId = 10003;

    public const int ControlTypePropertyId = 30003;
    public const int NamePropertyId = 30005;
    public const int IsKeyboardFocusablePropertyId = 30009;
    public const int IsEnabledPropertyId = 30010;
    public const int AutomationIdPropertyId = 30011;
    public const int ClassNamePropertyId = 30012;
    public const int HelpTextPropertyId = 30013;
    public const int IsControlElementPropertyId = 30016;
    public const int IsContentElementPropertyId = 30017;
    public const int IsOffscreenPropertyId = 30022;

    public const int ButtonControlTypeId = 50000;
    public const int SliderControlTypeId = 50015;
    public const int ToolBarControlTypeId = 50021;

    public const int S_OK = 0;
    public const int E_INVALIDARG = unchecked((int)0x80070057);
    public const int UIA_E_ELEMENTNOTAVAILABLE = unchecked((int)0x80040201);
    public const int UIA_E_ELEMENTNOTENABLED = unchecked((int)0x80040200);

    [LibraryImport("uiautomationcore.dll")]
    public static partial nint UiaReturnRawElementProvider(nint window, nint wParam, nint lParam, nint provider);

    [LibraryImport("uiautomationcore.dll")]
    public static partial int UiaHostProviderFromHwnd(nint window, nint* provider);

    [LibraryImport("oleaut32.dll")]
    public static partial nint SafeArrayCreateVector(ushort type, int lowerBound, uint count);

    [LibraryImport("oleaut32.dll")]
    public static partial int SafeArrayPutElement(nint array, int* index, void* value);
}
