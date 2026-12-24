namespace ChessEngine;

internal static class Program
{
    // WinForms needs the UI thread to be a "single-threaded apartment".
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();   // high-DPI, visual styles, default font
        Application.Run(new MainForm());          // shows the window and runs the message loop
    }
}
