// The full-screen window of the start screen. C# 5 only.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class Splash : Form
{
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    private double _seconds;

    public Splash()
    {
        FormBorderStyle = FormBorderStyle.None;
        BackColor = Art.Background;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = Screen.PrimaryScreen.Bounds;
        TopMost = true;
        // Just under fully opaque from the start, so that fading later does not flash.
        Opacity = 0.999;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    public void Animate(double seconds)
    {
        _seconds = seconds;
        Invalidate(Art.Line(ClientSize));
        // Hearthpad also asks to be on top while the PC starts: this screen stays above it until it fades.
        SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Art.Draw(e.Graphics, ClientSize, _seconds);
    }
}
