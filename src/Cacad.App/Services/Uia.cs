using System.Runtime.InteropServices;

namespace Cacad;

/// <summary>Just enough of Windows' UI Automation to find a button in another app's window by name and press it (the
/// Leave button of a meeting, a notification on screen). Call from a background thread: other apps can be slow.</summary>
internal static class Uia
{
    private const int InvokeId = 10000, ToggleId = 10015, Button = 50000, CheckBox = 50002, MenuItem = 50011;

    /// <summary>Presses the first thing under <paramref name="hwnd"/> whose name passes; buttons only, or anything
    /// that can be pressed. False when there is none.</summary>
    public static bool Press(IntPtr hwnd, Func<string, bool> match, bool buttonsOnly)
    {
        try
        {
            var uia = (IUIAutomation)new CUIAutomation();
            if (uia.ElementFromHandle(hwnd, out var root) != 0 || root == null) return false;
            if (uia.CreateTrueCondition(out var any) != 0) return false;
            if (root.FindAll(4 /* descendants */, any, out var list) != 0 || list == null) return false;
            list.get_Length(out int n);
            for (int i = 0; i < n; i++)
            {
                if (list.GetElement(i, out var el) != 0 || el == null) continue;
                if (el.get_CurrentName(out var name) != 0 || string.IsNullOrWhiteSpace(name) || !match(name.Trim())) continue;
                if (buttonsOnly)
                {
                    el.get_CurrentControlType(out int type);
                    if (type is not (Button or CheckBox or MenuItem)) continue;
                }
                if (el.GetCurrentPattern(InvokeId, out var p) == 0 && p is IInvoke inv && inv.Invoke() == 0) return true;
                if (el.GetCurrentPattern(ToggleId, out p) == 0 && p is IToggle tog && tog.Toggle() == 0) return true;
            }
        }
        catch { }
        return false;
    }

    [ComImport, Guid("ff48dba4-60ef-4201-aa87-54103eef594e")] private class CUIAutomation { }

    [ComImport, Guid("352ffba8-0973-437c-a61f-f64cafd81df9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface ICondition { }

    [ComImport, Guid("fb377fbe-8ea6-46d5-9c73-6499642d3059"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInvoke { [PreserveSig] int Invoke(); }

    [ComImport, Guid("94cf8058-9b8d-4ab9-8bfd-4cd0a33c8c70"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToggle { [PreserveSig] int Toggle(); }

    [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IArray
    {
        [PreserveSig] int get_Length(out int length);
        [PreserveSig] int GetElement(int i, out IElement? el);
    }

    // Methods in the order they sit in Windows' interface; the ones not used are placeholders.
    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IElement
    {
        void SetFocus();
        void GetRuntimeId();
        void FindFirst();
        [PreserveSig] int FindAll(int scope, ICondition condition, out IArray? found);
        void FindFirstBuildCache();
        void FindAllBuildCache();
        void BuildUpdatedCache();
        void GetCurrentPropertyValue();
        void GetCurrentPropertyValueEx();
        void GetCachedPropertyValue();
        void GetCachedPropertyValueEx();
        void GetCurrentPatternAs();
        void GetCachedPatternAs();
        [PreserveSig] int GetCurrentPattern(int id, [MarshalAs(UnmanagedType.IUnknown)] out object? pattern);
        void GetCachedPattern();
        void GetCachedParent();
        void GetCachedChildren();
        void get_CurrentProcessId();
        [PreserveSig] int get_CurrentControlType(out int type);
        void get_CurrentLocalizedControlType();
        [PreserveSig] int get_CurrentName([MarshalAs(UnmanagedType.BStr)] out string? name);
    }

    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void CompareElements();
        void CompareRuntimeIds();
        void GetRootElement();
        [PreserveSig] int ElementFromHandle(IntPtr hwnd, out IElement? el);
        void ElementFromPoint();
        void GetFocusedElement();
        void GetRootElementBuildCache();
        void ElementFromHandleBuildCache();
        void ElementFromPointBuildCache();
        void GetFocusedElementBuildCache();
        void CreateTreeWalker();
        void get_ControlViewWalker();
        void get_ContentViewWalker();
        void get_RawViewWalker();
        void get_RawViewCondition();
        void get_ControlViewCondition();
        void get_ContentViewCondition();
        void CreateCacheRequest();
        [PreserveSig] int CreateTrueCondition(out ICondition condition);
    }
}
