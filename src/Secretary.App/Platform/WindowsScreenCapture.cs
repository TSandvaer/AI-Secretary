using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.Versioning;
using Secretary.Core;

namespace Secretary.App.Platform;

/// <summary>
/// Captures one monitor to PNG bytes.
/// </summary>
/// <remarks>
/// <para><b>On-demand only.</b> There is no timer, no polling, and no background capture: the
/// only caller is the hotkey-driven modal, and the bitmap is disposed as soon as it is encoded.
/// Continuous capture is what makes a process behaviourally indistinguishable from spyware, and
/// Windows Defender has been observed blocking exactly that pattern on this machine.</para>
/// <para><b>Plain encoder, deliberately.</b> The bitmap is saved with
/// <c>Image.Save(stream, ImageFormat.Png)</c>. The
/// <c>ImageCodecInfo.GetImageEncoders()</c> + <c>EncoderParameters(Encoder.Quality)</c> +
/// <c>Save(codec, params)</c> pattern, combined with <c>CopyFromScreen</c>, matches a
/// screenshot-stealer signature and has tripped Defender's AMSI here before. Do not reintroduce
/// the quality encoder to tune file size.</para>
/// <para><b>Nothing leaves the machine in v1.</b> Bytes go to the modal preview and are dropped.
/// Transmission is gated behind <see cref="SecretarySettings.SendCapturesToApi"/>, which ships false.</para>
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsScreenCapture : IScreenCapture
{
    public byte[] CapturePng(PixelRect screen)
    {
        if (screen.Width <= 0 || screen.Height <= 0)
            return [];

        using var bitmap = new Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(
                screen.X, screen.Y, 0, 0,
                new Size(screen.Width, screen.Height),
                CopyPixelOperation.SourceCopy);
        }

        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }
}
