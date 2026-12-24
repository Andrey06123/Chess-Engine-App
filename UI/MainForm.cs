namespace ChessEngine;

// The main window. It is built in code (no designer file), so everything
// the window contains is visible right here.
// Rule for this project: chess logic lives in models/ (Board), never in UI/.
public class MainForm : Form
{
    private Board board = new();

    private readonly BoardControl boardView = new() { Dock = DockStyle.Fill, Margin = new Padding(8) };

    // Right-hand column: buttons, depth and analysis will go here.
    private readonly TableLayoutPanel sidePanel = new()
    {
        Dock = DockStyle.Fill,
        ColumnCount = 1,
        Padding = new Padding(4, 8, 8, 8),
    };

    public MainForm()
    {
        Text = "Chess Engine";
        ClientSize = new Size(1000, 660);
        MinimumSize = new Size(720, 480);
        StartPosition = FormStartPosition.CenterScreen;

        BuildLayout();
        boardView.Position = board;
        boardView.MoveChosen += OnMoveChosen;
    }

    // The board control reports a legal move; the form plays it on the Board.
    private void OnMoveChosen(string move)
    {
        board.MakeMove(move);
        boardView.PositionChanged();
    }

    // Two columns: the board takes all free space, the side panel is 380 px wide.
    private void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 380));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        root.Controls.Add(boardView, 0, 0);
        root.Controls.Add(sidePanel, 1, 0);
        Controls.Add(root);
    }
}
