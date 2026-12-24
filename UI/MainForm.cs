namespace ChessEngine;

// The main window. It is built in code (no designer file), so everything
// the window contains is visible right here.
// Rule for this project: chess logic lives in models/ (Board), never in UI/.
public class MainForm : Form
{
    public MainForm()
    {
        Text = "Chess Engine";
        ClientSize = new Size(1000, 660);
        MinimumSize = new Size(720, 480);
        StartPosition = FormStartPosition.CenterScreen;
    }
}
