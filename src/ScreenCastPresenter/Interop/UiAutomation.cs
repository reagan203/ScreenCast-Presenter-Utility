using System.Runtime.InteropServices;

namespace ScreenCastPresenter.Interop;

/// <summary>
/// Windows UI Automation, only what SCP needs: the password boxes in a window (FR-98), where the
/// focused element is (zoom following typing, FR-99), a browser's page area (FR-133) and the
/// address in its address bar (FR-24a). Called through raw pointers, like
/// <see cref="RawCom"/>: these run several times a second for as long as something is shown, and
/// every object through .NET's built-in COM wrappers leaves memory behind. Method slots are from
/// UIAutomationClient.h (Windows SDK 10.0.26100). One instance per thread; not thread-safe.
/// </summary>
internal sealed unsafe partial class UiAutomation : IDisposable
{
    private static readonly Guid ClsidCUIAutomation = new("ff48dba4-60ef-4201-aa87-54103eef594e");
    private static readonly Guid IidIUIAutomation = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");

    // IUIAutomation
    private const int SlotElementFromHandle = 6, SlotGetFocusedElement = 8, SlotCreatePropertyCondition = 23;

    // IUIAutomationElement
    private const int SlotFindFirst = 5, SlotFindAll = 6, SlotGetCurrentPropertyValue = 10, SlotCurrentProcessId = 20, SlotCurrentIsOffscreen = 38, SlotCurrentBoundingRectangle = 43;

    // IUIAutomationElementArray
    private const int SlotLength = 3, SlotGetElement = 4;

    private const int IsPasswordPropertyId = 30019;
    private const int ControlTypePropertyId = 30003, DocumentControlTypeId = 50030;
    private const int ClassNamePropertyId = 30012, ValueValuePropertyId = 30045;
    private const ushort VtI4 = 3, VtBstr = 8;
    private const int TreeScopeDescendants = 4;
    private const ushort VtBool = 11;
    private const uint CoinitMultithreaded = 0, ClsctxInprocServer = 1;

    /// <summary>At most this many password boxes are covered in one window.</summary>
    public const int MaxBoxes = 32;

    /// <summary>
    /// The address bar of Chrome, Edge, Brave, Opera and the other Chromium browsers: its class
    /// name, the same in every language (its name, "Address and search bar", is translated).
    /// </summary>
    public const string ChromiumAddressBarClass = "OmniboxViewViews";

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint coinit);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint obj);

    [LibraryImport("oleaut32.dll")]
    private static partial int VariantClear(Variant* variant);

    [StructLayout(LayoutKind.Sequential)]
    private struct Variant
    {
        public ushort Vt;
        public ushort Reserved1, Reserved2, Reserved3;
        public long Data;
        public long Data2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    private nint _uia, _isPassword, _isDocument, _isAddressBar;

    private UiAutomation(nint uia, nint isPassword)
    {
        _uia = uia;
        _isPassword = isPassword;
    }

    /// <summary>UI Automation for the calling thread (made multithreaded if it isn't yet); null when Windows can't give it.</summary>
    public static UiAutomation? Create()
    {
        _ = CoInitializeEx(0, CoinitMultithreaded); // S_FALSE or "changed mode" are both fine: COM is ready either way
        if (CoCreateInstance(ClsidCUIAutomation, 0, ClsctxInprocServer, IidIUIAutomation, out nint uia) < 0 || uia == 0) return null;
        var value = new Variant { Vt = VtBool, Data = 0xFFFF }; // VARIANT_TRUE
        nint condition;
        int hr = ((delegate* unmanaged[Stdcall]<nint, int, Variant, nint*, int>)Slot(uia, SlotCreatePropertyCondition))(uia, IsPasswordPropertyId, value, &condition);
        if (hr < 0 || condition == 0)
        {
            Marshal.Release(uia);
            return null;
        }
        return new UiAutomation(uia, condition);
    }

    private static void* Slot(nint obj, int index) => (*(void***)obj)[index];

    /// <summary>
    /// The password boxes in <paramref name="window"/> that are on screen, in screen coordinates
    /// (physical pixels for a DPI-aware caller). Empty when there are none or the window can't say.
    /// </summary>
    public List<Rectangle> PasswordBoxes(nint window)
    {
        var boxes = new List<Rectangle>();
        if (_uia == 0 || window == 0) return boxes;
        nint element = 0, found = 0;
        try
        {
            if (((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(_uia, SlotElementFromHandle))(_uia, window, &element) < 0 || element == 0) return boxes;
            if (((delegate* unmanaged[Stdcall]<nint, int, nint, nint*, int>)Slot(element, SlotFindAll))(element, TreeScopeDescendants, _isPassword, &found) < 0 || found == 0) return boxes;
            int count;
            if (((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(found, SlotLength))(found, &count) < 0) return boxes;
            for (int i = 0; i < count && boxes.Count < MaxBoxes; i++)
            {
                nint box;
                if (((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Slot(found, SlotGetElement))(found, i, &box) < 0 || box == 0) continue;
                try
                {
                    if (BoundsOf(box) is { } r && !IsOffscreen(box)) boxes.Add(r);
                }
                finally
                {
                    Marshal.Release(box);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or SEHException)
        {
            System.Diagnostics.Debug.WriteLine(ex); // an app that went away mid-question
        }
        finally
        {
            if (found != 0) Marshal.Release(found);
            if (element != 0) Marshal.Release(element);
        }
        return boxes;
    }

    /// <summary>Where the focused element is (screen coordinates) when it belongs to process <paramref name="processId"/>; null otherwise.</summary>
    public Rectangle? FocusedIn(uint processId)
    {
        if (_uia == 0) return null;
        nint element = 0;
        try
        {
            if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_uia, SlotGetFocusedElement))(_uia, &element) < 0 || element == 0) return null;
            int pid;
            if (((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(element, SlotCurrentProcessId))(element, &pid) < 0 || (uint)pid != processId) return null;
            return BoundsOf(element);
        }
        catch (Exception ex) when (ex is COMException or SEHException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return null;
        }
        finally
        {
            if (element != 0) Marshal.Release(element);
        }
    }

    /// <summary>
    /// The page area of a browser window (FR-133): the biggest document on screen inside
    /// <paramref name="window"/>, in screen coordinates; null when there's none (the page is
    /// loading, the browser doesn't say, or it isn't a browser).
    /// </summary>
    public Rectangle? DocumentIn(nint window)
    {
        if (_uia == 0 || window == 0) return null;
        if (_isDocument == 0)
        {
            var value = new Variant { Vt = VtI4, Data = DocumentControlTypeId };
            nint condition;
            if (((delegate* unmanaged[Stdcall]<nint, int, Variant, nint*, int>)Slot(_uia, SlotCreatePropertyCondition))(_uia, ControlTypePropertyId, value, &condition) < 0 || condition == 0) return null;
            _isDocument = condition;
        }
        nint element = 0, found = 0;
        Rectangle? best = null;
        try
        {
            if (((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(_uia, SlotElementFromHandle))(_uia, window, &element) < 0 || element == 0) return null;
            if (((delegate* unmanaged[Stdcall]<nint, int, nint, nint*, int>)Slot(element, SlotFindAll))(element, TreeScopeDescendants, _isDocument, &found) < 0 || found == 0) return null;
            int count;
            if (((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(found, SlotLength))(found, &count) < 0) return null;
            for (int i = 0; i < count && i < 64; i++)
            {
                nint doc;
                if (((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Slot(found, SlotGetElement))(found, i, &doc) < 0 || doc == 0) continue;
                try
                {
                    if (BoundsOf(doc) is { } r && !IsOffscreen(doc) && (best is not { } b || (long)r.Width * r.Height > (long)b.Width * b.Height)) best = r;
                }
                finally
                {
                    Marshal.Release(doc);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or SEHException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return null;
        }
        finally
        {
            if (found != 0) Marshal.Release(found);
            if (element != 0) Marshal.Release(element);
        }
        return best;
    }

    /// <summary>
    /// The address bar of a Chromium browser window (<see cref="ChromiumAddressBarClass"/>), to read
    /// with <see cref="ValueOf"/> and give back with <see cref="Release"/>; 0 when there's none
    /// (Firefox, an installed web app, not a browser). Finding it walks the window's controls
    /// (about 20 ms); reading it afterwards takes a fraction of a millisecond.
    /// </summary>
    public nint AddressBarIn(nint window)
    {
        if (_uia == 0 || window == 0) return 0;
        if (_isAddressBar == 0)
        {
            nint name = Marshal.StringToBSTR(ChromiumAddressBarClass);
            try
            {
                var value = new Variant { Vt = VtBstr, Data = name };
                nint condition;
                // The condition keeps its own copy of the name.
                if (((delegate* unmanaged[Stdcall]<nint, int, Variant, nint*, int>)Slot(_uia, SlotCreatePropertyCondition))(_uia, ClassNamePropertyId, value, &condition) < 0 || condition == 0) return 0;
                _isAddressBar = condition;
            }
            finally
            {
                Marshal.FreeBSTR(name);
            }
        }
        nint element = 0, found = 0;
        try
        {
            if (((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(_uia, SlotElementFromHandle))(_uia, window, &element) < 0 || element == 0) return 0;
            if (((delegate* unmanaged[Stdcall]<nint, int, nint, nint*, int>)Slot(element, SlotFindFirst))(element, TreeScopeDescendants, _isAddressBar, &found) < 0) found = 0;
            return found;
        }
        catch (Exception ex) when (ex is COMException or SEHException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return 0;
        }
        finally
        {
            if (element != 0) Marshal.Release(element);
        }
    }

    /// <summary>What an element holds as text (UI Automation's Value), e.g. the address in an address bar; null when it can't say (gone, or no value).</summary>
    public static string? ValueOf(nint element)
    {
        if (element == 0) return null;
        Variant value = default;
        try
        {
            if (((delegate* unmanaged[Stdcall]<nint, int, Variant*, int>)Slot(element, SlotGetCurrentPropertyValue))(element, ValueValuePropertyId, &value) < 0) return null;
            return value.Vt == VtBstr && value.Data != 0 ? Marshal.PtrToStringBSTR((nint)value.Data) : null;
        }
        catch (Exception ex) when (ex is COMException or SEHException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return null;
        }
        finally
        {
            _ = VariantClear(&value);
        }
    }

    /// <summary>Gives back an element from <see cref="AddressBarIn"/>.</summary>
    public static void Release(nint element)
    {
        if (element != 0) Marshal.Release(element);
    }

    private static Rectangle? BoundsOf(nint element)
    {
        Rect r;
        if (((delegate* unmanaged[Stdcall]<nint, Rect*, int>)Slot(element, SlotCurrentBoundingRectangle))(element, &r) < 0) return null;
        long width = (long)r.Right - r.Left, height = (long)r.Bottom - r.Top;
        if (width < 1 || height < 1 || width > 100_000 || height > 100_000) return null; // empty (not laid out) or nonsense
        return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }

    private static bool IsOffscreen(nint element)
    {
        int offscreen;
        return ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(element, SlotCurrentIsOffscreen))(element, &offscreen) >= 0 && offscreen != 0;
    }

    public void Dispose()
    {
        if (_isPassword != 0) Marshal.Release(_isPassword);
        if (_isDocument != 0) Marshal.Release(_isDocument);
        if (_isAddressBar != 0) Marshal.Release(_isAddressBar);
        _isDocument = _isAddressBar = 0;
        if (_uia != 0) Marshal.Release(_uia);
        _isPassword = _uia = 0;
    }
}
