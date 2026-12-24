namespace ChessEngine;

// The main window. It is built in code (no designer file), so everything
// the window contains is visible right here.
// Rule for this project: chess logic lives in models/ (Board), never in UI/.
public class MainForm : Form
{
    private const int EngineDepth = 4;   // replaced by the depth selector in step 8

    private Board board = new();

    private readonly BoardControl boardView = new() { Dock = DockStyle.Fill, Margin = new Padding(8) };

    private readonly Button newGameButton = new() { Text = "New game", AutoSize = true };
    private readonly Button undoButton = new() { Text = "Undo", AutoSize = true };
    private readonly Button flipButton = new() { Text = "Flip board", AutoSize = true };
    private readonly Button engineMoveButton = new() { Text = "Engine move", AutoSize = true };

    private readonly Label statusLabel = new()
    {
        AutoSize = true,
        Font = new Font("Segoe UI", 11f, FontStyle.Bold),
        Margin = new Padding(3, 10, 3, 6),
    };

    // Right-hand column: buttons, status and (later) the analysis.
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

        boardView.MoveChosen += OnMoveChosen;
        newGameButton.Click += (_, _) => { board = new Board(); PositionChanged(); };
        undoButton.Click += (_, _) => { if (board.UndoMove()) PositionChanged(); };
        flipButton.Click += (_, _) => boardView.Flipped = !boardView.Flipped;
        engineMoveButton.Click += OnEngineMoveClick;

        PositionChanged();
    }

    private void BuildLayout()
    {
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([newGameButton, undoButton, flipButton, engineMoveButton]);

        sidePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // buttons
        sidePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // status
        sidePanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // free space
        sidePanel.Controls.Add(buttons, 0, 0);
        sidePanel.Controls.Add(statusLabel, 0, 1);

        // Two columns: the board takes all free space, the side panel is 380 px wide.
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 380));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(boardView, 0, 0);
        root.Controls.Add(sidePanel, 1, 0);
        Controls.Add(root);
    }

    // The board control reports a legal move; the form plays it on the Board.
    private void OnMoveChosen(string move)
    {
        board.MakeMove(move);
        PositionChanged();
    }

    // Everything that must happen after the position on screen changed.
    private void PositionChanged()
    {
        boardView.Position = board;          // also clears the selection
        statusLabel.Text = board.WhiteToMove ? "White to move" : "Black to move";
        undoButton.Enabled = board.MoveCount > 0;
    }

    // The search runs on a thread-pool thread (Task.Run) and on a COPY of
    // the board, so the window keeps responding and the shown board never
    // changes under our feet. "await" comes back to the UI thread afterwards.
    private async void OnEngineMoveClick(object? sender, EventArgs e)
    {
        Board copy = board.Clone();
        SetThinking(true);
        try
        {
            string move = await Task.Run(() => copy.FindBestMove(EngineDepth));
            if (move != "") board.MakeMove(move);
        }
        finally
        {
            SetThinking(false);
            PositionChanged();
        }
    }

    // While the engine thinks, nothing may change the position.
    private void SetThinking(bool thinking)
    {
        boardView.Enabled = !thinking;
        newGameButton.Enabled = !thinking;
        undoButton.Enabled = !thinking;
        engineMoveButton.Enabled = !thinking;
        if (thinking) statusLabel.Text = "Engine is thinking...";
    }
}
