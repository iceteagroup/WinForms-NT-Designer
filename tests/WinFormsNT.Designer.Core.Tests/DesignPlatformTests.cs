// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Core.Rendering;

namespace WinFormsNT.Designer.Core.Tests;

/// <summary>The design platform renders winforms-nt forms offscreen and reports every present.</summary>
public class DesignPlatformTests
{
    private static readonly UiThread s_ui = UiThread.Current;
    private static readonly Color s_background = Color.FromArgb(0x12, 0x34, 0x56);

    /// <summary>A form that never takes the focus (no focus cues or carets that change pixels over time).</summary>
    private sealed class SampleForm : Form
    {
        protected override bool ShowWithoutActivation => true;
    }

    private static (SampleForm Form, DesignWindow Window) ShowForm(Size clientSize)
    {
        SampleForm form = new() { ClientSize = clientSize, BackColor = Color.White, Text = "Sample", StartPosition = FormStartPosition.Manual, Location = Point.Empty };
        form.Controls.Add(new Button { Text = "OK", Bounds = new Rectangle(20, 20, 120, 40), BackColor = Color.Red });
        DesignWindow? created = null;
        void OnCreated(DesignWindow w) => created = w;
        s_ui.Platform.WindowCreated += OnCreated;
        try
        {
            form.Show();
        }
        finally
        {
            s_ui.Platform.WindowCreated -= OnCreated;
        }

        Assert.NotNull(created);
        return (form, created);
    }

    [Fact]
    public async Task Install_ReturnsOnePlatformForTheProcess()
    {
        DesignPlatform platform = s_ui.Platform;

        Assert.Same(platform, DesignPlatform.Install());
        Assert.Same(platform, await s_ui.InvokeAsync(() => Application.Platform));
        Assert.Equal("Design", platform.Name);
    }

    [Fact]
    public async Task InvokeAsync_RunsOnTheUiThread_AndPropagatesExceptions()
    {
        Assert.True(await s_ui.InvokeAsync(() => s_ui.IsCurrentThread));
        Assert.False(s_ui.IsCurrentThread);
        await Assert.ThrowsAsync<InvalidOperationException>(() => s_ui.InvokeAsync<int>(() => throw new InvalidOperationException("x")));
    }

    [Fact]
    public void ShownForm_IsPresented_AndSurfacePixelsMatchWinFormsNT()
    {
        s_ui.Invoke(() =>
        {
            (SampleForm form, DesignWindow window) = ShowForm(new Size(300, 200));
            using SurfacePixels pixels = new(window, s_background);
            using RawSurface raw = new(window);
            List<(Rectangle Dirty, bool Resized)> changes = [];
            pixels.Changed += (dirty, resized) => changes.Add((dirty, resized));
            form.Invalidate();
            UiThread.DoEvents();

            Bitmap reference = window.Inner.Surface!;
            Assert.Equal(reference.Size, pixels.Size);
            Assert.NotEmpty(changes);
            raw.AssertMatches(pixels);

            // The button's red face is there.
            Point client = form.PointToScreen(Point.Empty);
            Color face = reference.GetPixel(client.X - form.Left + 80, client.Y - form.Top + 40);
            Assert.True(face.R > 150 && face.G < 60 && face.B < 60, face.ToString());
            form.Close();
        });
    }

    [Fact]
    public void SetScale_RendersAtTheDeviceScale_WithoutChangingLayout()
    {
        s_ui.Invoke(() =>
        {
            (SampleForm form, DesignWindow window) = ShowForm(new Size(200, 100));
            UiThread.DoEvents();
            Size logical = form.Size;
            using SurfacePixels pixels = new(window, s_background);
            using RawSurface raw = new(window);
            bool resized = false;
            pixels.Changed += (_, r) => resized |= r;

            window.SetScale(2);
            UiThread.DoEvents();

            Assert.True(resized);
            Assert.Equal(logical, form.Size);
            Assert.Equal(new Size(logical.Width * 2, logical.Height * 2), pixels.Size);
            Assert.Equal(2f, pixels.Scale);
            raw.AssertMatches(pixels);
            form.Close();
        });
    }

    [Fact]
    public void SwapRedBlue_TurnsBgraIntoRgba()
    {
        byte[] pixels = [1, 2, 3, 4, 10, 20, 30, 40];

        SurfacePixels.SwapRedBlue(pixels);

        Assert.Equal(new byte[] { 3, 2, 1, 4, 30, 20, 10, 40 }, pixels);
    }

    [Fact]
    public void CompositeOver_BlendsTranslucentPixelsOverTheBackground_AndKeepsOpaqueOnes()
    {
        byte[] pixels = [10, 20, 30, 255, 200, 100, 0, 0, 255, 255, 255, 128];

        SurfacePixels.CompositeOver(pixels, s_background);

        Assert.Equal(new byte[]
        {
            10, 20, 30, 255,
            0x12, 0x34, 0x56, 255,
            (byte)(((255 * 128) + (0x12 * 127) + 127) / 255), (byte)(((255 * 128) + (0x34 * 127) + 127) / 255), (byte)(((255 * 128) + (0x56 * 127) + 127) / 255), 255,
        }, pixels);
    }

    /// <summary>
    ///  The ground truth: the raw back buffer winforms-nt presents (memory order B, G, R, A, straight alpha), copied at
    ///  every present, composited over the background with the documented formula.
    /// </summary>
    private sealed class RawSurface : IDisposable
    {
        private readonly DesignWindow _window;
        private byte[] _bgra = [];
        private Size _size;

        public RawSurface(DesignWindow window)
        {
            _window = window;
            window.Presented += OnPresented;
        }

        private void OnPresented(DesignWindow window, Bitmap surface, Rectangle dirty)
        {
            _size = surface.Size;
            BitmapData data = surface.LockBits(new Rectangle(Point.Empty, surface.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                _bgra = new byte[surface.Width * surface.Height * 4];
                for (int y = 0; y < surface.Height; y++)
                {
                    Marshal.Copy(data.Scan0 + (y * data.Stride), _bgra, y * surface.Width * 4, surface.Width * 4);
                }
            }
            finally
            {
                surface.UnlockBits(data);
            }
        }

        public void AssertMatches(SurfacePixels pixels)
        {
            Assert.Equal(_size, pixels.Size);
            byte[] rgba = new byte[_size.Width * _size.Height * 4];
            pixels.CopyTo(new Rectangle(Point.Empty, _size), rgba);
            for (int i = 0; i < rgba.Length; i += 4)
            {
                int a = _bgra[i + 3];
                int Blend(int c, int bg) => ((c * a) + (bg * (255 - a)) + 127) / 255;
                (int r, int g, int b) = (Blend(_bgra[i + 2], s_background.R), Blend(_bgra[i + 1], s_background.G), Blend(_bgra[i], s_background.B));
                if (rgba[i] != r || rgba[i + 1] != g || rgba[i + 2] != b || rgba[i + 3] != 255)
                {
                    int p = i / 4;
                    Assert.Fail($"Pixel ({p % _size.Width},{p / _size.Width}): expected ({r},{g},{b},255), got ({rgba[i]},{rgba[i + 1]},{rgba[i + 2]},{rgba[i + 3]}).");
                }
            }
        }

        public void Dispose() => _window.Presented -= OnPresented;
    }
}
