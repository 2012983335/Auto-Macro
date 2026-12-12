using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace BAAxis;

// Lock each sampled region once. Coordinates are relative to the rectangle.
internal readonly ref struct PixelRegion(Bitmap image, Rectangle bounds)
{
    private readonly BitmapData data = image.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);

    public Color this[int x, int y]
    {
        get
        {
            if ((uint)x >= data.Width || (uint)y >= data.Height) throw new ArgumentOutOfRangeException();
            return Color.FromArgb(Marshal.ReadInt32(data.Scan0 + y * data.Stride, x * 4));
        }
    }

    public void Dispose() => image.UnlockBits(data);
}
