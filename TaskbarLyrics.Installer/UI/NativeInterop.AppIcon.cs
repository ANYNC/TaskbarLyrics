using System.Runtime.InteropServices;

namespace TaskbarLyrics.Installer.UI;

internal static unsafe partial class NativeInterop
{
    // The .NET ApplicationIcon resource is shared by the window class and the header.
    public const int AppIconResourceId = 32512;
    private const uint ImageIcon = 1;
    private const uint WicBitmapInterpolationModeFant = 3;
    private static readonly Guid ClsidWicImagingFactory = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid IidWicImagingFactory = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
    private static readonly Guid WicPixelFormat32BppPbgra = new("6fddc324-4e03-4bfe-b185-3d77768dc910");

    // Returns an ID2D1Bitmap owned by the caller, or null for the text fallback.
    public static void* CreateAppIconBitmap(nint module, void* renderTarget, uint pixels)
    {
        // Request the largest embedded frame, not the system-sized caption icon.
        var icon = LoadImageW(module, AppIconResourceId, ImageIcon, 256, 256, 0);
        if (icon == 0)
        {
            return null;
        }

        void* factory = null;
        void* source = null;
        void* converted = null;
        void* scaler = null;
        try
        {
            var clsid = ClsidWicImagingFactory;
            var iid = IidWicImagingFactory;
            if (CoCreateInstance(&clsid, null, 1, &iid, out factory) < 0)
            {
                return null;
            }

            var wic = *(nint**)factory;
            // IWICImagingFactory::CreateBitmapFromHICON and CreateBitmapScaler.
            var fromIcon = (delegate* unmanaged[Stdcall]<void*, nint, void**, int>)wic[22];
            var createScaler = (delegate* unmanaged[Stdcall]<void*, void**, int>)wic[11];
            var format = WicPixelFormat32BppPbgra;
            if (fromIcon(factory, icon, &source) < 0 ||
                WICConvertBitmapSource(&format, source, out converted) < 0 ||
                createScaler(factory, &scaler) < 0)
            {
                return null;
            }

            // IWICBitmapScaler::Initialize. Filter premultiplied pixels to keep the corners clean.
            var initialize = (delegate* unmanaged[Stdcall]<void*, void*, uint, uint, uint, int>)(*(nint**)scaler)[8];
            if (initialize(scaler, converted, pixels, pixels, WicBitmapInterpolationModeFant) < 0)
            {
                return null;
            }

            // ID2D1RenderTarget::CreateBitmapFromWicBitmap copies the scaled image.
            void* bitmap = null;
            var createBitmap = (delegate* unmanaged[Stdcall]<void*, void*, void*, void**, int>)(*(nint**)renderTarget)[5];
            return createBitmap(renderTarget, scaler, null, &bitmap) >= 0 ? bitmap : null;
        }
        finally
        {
            ComRelease(ref scaler);
            ComRelease(ref converted);
            ComRelease(ref source);
            ComRelease(ref factory);
            _ = DestroyIcon(icon);
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint LoadImageW(nint instance, nint name, uint type, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int DestroyIcon(nint icon);

    [LibraryImport("windowscodecs.dll")]
    private static partial int WICConvertBitmapSource(Guid* format, void* source, out void* converted);
}
