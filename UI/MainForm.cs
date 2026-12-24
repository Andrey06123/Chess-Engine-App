using System.Text;

namespace ChessEngine;

// The main window. It is built in code (no designer file), so everything
// the window contains is visible right here.
// Rule for this project: chess logic lives in models/ (Board), never in UI/.
// This class only decides WHEN to call the engine and shows the results.
public class MainForm : Form
{
    private const int TopMoveCount = 3;

    private Board board = new();

    private readonly BoardControl boardView = new() { Dock = DockStyle.Fill, Margin = new Padding(8) };

    private readonly Button newGameButton = new() { Text = "New game", AutoSize = true };
    private readonly Button undoButton = new() { Text = "Undo", AutoSize = true };
    private readonly Button flipButton = new() { Text = "Flip board", AutoSize = true };
    private readonly Button engineMoveButton = new() { Text = "Engine move", AutoSize = true };

    // Up to 30. Each extra ply costs roughly 2-4x more time, so very deep
    // searches can take minutes; the panel shows every finished depth on the
    // way, and "Play now" plays the best move found so far.
    private readonly NumericUpDown depthSelector = new()
    {
        Minimum = 1,
        Maximum = 30,
        Value = 4,
        Width = 60,
    };

    // Which side the computer plays by itself.
    private enum ComputerSide { Nobody, Black, White, Both }

    private readonly ComboBox computerSelector = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        Width = 90,
    };

    // A computer move is shown no sooner than this after the position
    // appeared, so you can follow the game (also computer vs computer).
    private const int MinimumAutoMoveMs = 400;

    private readonly Label statusLabel = new()
    {
        AutoSize = true,
        Font = new Font("Segoe UI", 11f, FontStyle.Bold),
        Margin = new Padding(3, 10, 3, 6),
    };

    private readonly Label analysisHeader = new() { AutoSize = true, Margin = new Padding(3, 6, 3, 3) };

    private readonly TextBox analysisBox = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        WordWrap = true,
        ScrollBars = ScrollBars.Vertical,
        Font = new Font("Consolas", 11f),
        BackColor = SystemColors.Window,
    };

    // Right-hand column: buttons, depth, status and the analysis.
    private readonly TableLayoutPanel sidePanel = new()
    {
        Dock = DockStyle.Fill,
        ColumnCount = 1,
        Padding = new Padding(4, 8, 8, 8),
    };

    // ----- analysis state (only touched on the UI thread) -----
    private CancellationTokenSource? analysisCts;      // cancels the running search
    private List<AnalysisLine> latestLines = new();    // deepest finished result so far
    private bool analysisFinished;                     // reached the selected depth?
    private bool engineMovePending;                    // "Engine move" waits for the search
    private GameStatus status;                         // of the shown position
    private int positionVersion;                       // +1 on every position change
    private readonly System.Diagnostics.Stopwatch positionClock = new();   // since the last change

    public MainForm()
    {
        Text = "Chess Engine";
        ClientSize = new Size(1000, 660);
        MinimumSize = new Size(720, 480);
        StartPosition = FormStartPosition.CenterScreen;

        computerSelector.Items.AddRange(Enum.GetValues<ComputerSide>().Cast<object>().ToArray());
        computerSelector.SelectedItem = ComputerSide.Nobody;

        BuildLayout();

        boardView.MoveChosen += OnMoveChosen;
        newGameButton.Click += (_, _) => { board = new Board(); PositionChanged(); };
        undoButton.Click += (_, _) => OnUndoClick();
        flipButton.Click += (_, _) => boardView.Flipped = !boardView.Flipped;
        engineMoveButton.Click += (_, _) => OnEngineMoveClick();
        depthSelector.ValueChanged += (_, _) => StartAnalysis();   // new depth: restart
        computerSelector.SelectedIndexChanged += (_, _) => OnComputerSideChanged();
    }

    // ---------------- computer opponent ----------------

    private ComputerSide Computer => (ComputerSide)computerSelector.SelectedItem!;

    private bool IsComputerSide(bool white) =>
        Computer == ComputerSide.Both || Computer == (white ? ComputerSide.White : ComputerSide.Black);

    private bool ComputerToMove => status == GameStatus.InProgress && IsComputerSide(board.WhiteToMove);

    private void OnComputerSideChanged()
    {
        // Put the human's pieces at the bottom.
        if (Computer == ComputerSide.White) boardView.Flipped = true;
        else if (Computer == ComputerSide.Black) boardView.Flipped = false;

        if (!ComputerToMove) engineMovePending = false;  // e.g. switched to "Nobody" while it thought
        UpdateTurn();
    }

    // Called whenever the position or the computer's side changes.
    // On the computer's turn: request an engine move (it is played when the
    // analysis reaches the selected depth) and keep the human's hands off the board.
    private void UpdateTurn()
    {
        boardView.Enabled = !ComputerToMove;
        statusLabel.Text = StatusText();

        if (ComputerToMove && !engineMovePending)
        {
            engineMovePending = true;
            if (analysisFinished) PlayEngineMoveSoon();
        }
        UpdateButtons();
    }

    // Against the computer, Undo also takes back the computer's reply,
    // otherwise the computer would just play it again.
    private void OnUndoClick()
    {
        if (!board.UndoMove()) return;

        if (Computer is ComputerSide.White or ComputerSide.Black)
            while (IsComputerSide(board.WhiteToMove) && board.UndoMove()) { }

        PositionChanged();
    }

    // Start the first analysis once the window is on screen.
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        PositionChanged();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        analysisCts?.Cancel();
        base.OnFormClosing(e);
    }

    private void BuildLayout()
    {
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([newGameButton, undoButton, flipButton, engineMoveButton]);

        var depthRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        depthRow.Controls.Add(new Label { Text = "Depth:", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
        depthRow.Controls.Add(depthSelector);
        depthRow.Controls.Add(new Label { Text = "Computer plays:", AutoSize = true, Margin = new Padding(12, 7, 3, 3) });
        depthRow.Controls.Add(computerSelector);

        sidePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // buttons
        sidePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // depth
        sidePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // status
        sidePanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // analysis header
        sidePanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // analysis lines
        sidePanel.Controls.Add(buttons, 0, 0);
        sidePanel.Controls.Add(depthRow, 0, 1);
        sidePanel.Controls.Add(statusLabel, 0, 2);
        sidePanel.Controls.Add(analysisHeader, 0, 3);
        sidePanel.Controls.Add(analysisBox, 0, 4);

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
        positionVersion++;
        positionClock.Restart();
        engineMovePending = false;           // a pending engine move was for the old position
        boardView.Position = board;          // also clears the selection
        status = board.GetStatus();
        StartAnalysis();
        UpdateTurn();                        // the computer's turn? then it starts thinking
    }

    private string StatusText()
    {
        string side = board.WhiteToMove ? "White" : "Black";
        string other = board.WhiteToMove ? "Black" : "White";
        string text = status switch
        {
            GameStatus.Checkmate => $"Checkmate! {other} wins",
            GameStatus.Stalemate => "Stalemate: draw",
            GameStatus.RepetitionDraw => "Draw by repetition",
            GameStatus.FiftyMoveDraw => "Draw by the 50-move rule",
            _ when board.InCheck() => $"{side} to move: check!",
            _ => $"{side} to move",
        };
        return ComputerToMove ? text + " (computer thinking...)" : text;
    }

    // ---------------- background analysis ----------------
    //
    // 1. Cancel the old search (its token is checked at every node).
    // 2. Clone the board: the search plays thousands of moves on its copy,
    //    while the shown board stays untouched and the user can keep clicking.
    // 3. Task.Run runs the search on a thread-pool thread, so the UI never freezes.
    // 4. Each finished depth is sent back to the UI thread through Progress<T>.
    // 5. Every search has its own CancellationTokenSource. Results whose source
    //    is no longer `analysisCts` belong to an old position and are ignored.
    private async void StartAnalysis()
    {
        analysisCts?.Cancel();
        var cts = new CancellationTokenSource();
        analysisCts = cts;

        latestLines = new();
        analysisFinished = false;

        if (status != GameStatus.InProgress)             // nothing to analyse
        {
            analysisCts = null;
            cts.Dispose();
            analysisHeader.Text = "Analysis";
            analysisBox.Text = status switch
            {
                GameStatus.Checkmate => "Checkmate: no legal moves.",
                GameStatus.Stalemate => "Stalemate: no legal moves, the game is a draw.",
                GameStatus.RepetitionDraw => "The same position appeared three times: draw.",
                _ => "50 moves each without a capture or pawn move: draw.",
            };
            UpdateButtons();
            return;
        }
        UpdateButtons();

        int depth = (int)depthSelector.Value;
        Board copy = board.Clone();

        analysisHeader.Text = $"Analysis: searching depth 1/{depth}...";
        analysisBox.Text = "";

        // Progress<T> remembers the UI thread and runs this callback there.
        IProgress<DepthResult> progress = new Progress<DepthResult>(result =>
        {
            if (cts != analysisCts) return;              // from an old search
            latestLines = result.Lines;
            ShowAnalysis(result, depth);
            UpdateButtons();                             // "Play now" becomes possible
        });

        var clock = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            // The callback runs on the search thread, so it may read `copy`
            // (the node counter) safely; Report() then hands the result to the UI.
            var lines = await Task.Run(
                () => copy.AnalyzeTopMoves(depth, TopMoveCount, cts.Token,
                    (d, l) => progress.Report(new DepthResult(d, l, copy.NodesSearched, clock.ElapsedMilliseconds))),
                cts.Token);

            if (cts != analysisCts) return;              // replaced meanwhile
            latestLines = lines;
            analysisFinished = true;
            if (engineMovePending) PlayEngineMoveSoon();
            else UpdateButtons();
        }
        catch (OperationCanceledException)
        {
            // Normal: the position or depth changed and a new search took over.
        }
        catch (Exception ex)
        {
            if (cts == analysisCts) analysisBox.Text = "Search error: " + ex.Message;
        }
        finally
        {
            if (cts == analysisCts) analysisCts = null;  // finished: nothing left to cancel
            cts.Dispose();
        }
    }

    // One finished depth of the background search, plus how much work it took.
    private record DepthResult(int Depth, List<AnalysisLine> Lines, long Nodes, long Milliseconds);

    // Example line:  1. +0.00  e2e4 e7e5 g1f3
    private void ShowAnalysis(DepthResult result, int targetDepth)
    {
        int depthDone = result.Depth;
        var lines = result.Lines;

        string progressText = depthDone >= targetDepth
            ? $"Analysis: depth {depthDone} (done)"
            : $"Analysis: depth {depthDone}, searching {depthDone + 1}/{targetDepth}...";

        // Invariant: "0.8 s", never "0,8 s", to match the scores below.
        double seconds = Math.Max(result.Milliseconds, 1) / 1000.0;
        string speed = FormatCount((long)(result.Nodes / seconds));
        analysisHeader.Text = progressText + "\n" + FormattableString.Invariant(
            $"{FormatCount(result.Nodes)} positions in {seconds:0.0} s ({speed}/s)");

        var text = new StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            string score = ScoreText.Format(lines[i].Score);
            text.AppendLine($"{i + 1}. {score,-6} {string.Join(" ", lines[i].Moves)}");
        }
        if (lines.Count < TopMoveCount)
            text.AppendLine(lines.Count == 1 ? "(only 1 legal move)" : $"(only {lines.Count} legal moves)");
        analysisBox.Text = text.ToString();
    }

    // 1234 -> "1.2k", 3456789 -> "3.5M"
    private static string FormatCount(long n) => n switch
    {
        >= 1_000_000 => FormattableString.Invariant($"{n / 1_000_000.0:0.0}M"),
        >= 1_000 => FormattableString.Invariant($"{n / 1_000.0:0.0}k"),
        _ => n.ToString(),
    };

    // ---------------- engine move ----------------
    //
    // The engine move comes from the analysis that is already running, so we
    // never run two searches at once:
    //  - analysis finished: play its best move immediately;
    //  - still searching: remember the request and play when it finishes;
    //  - clicked again while waiting ("Play now"): play the best move so far.
    private void OnEngineMoveClick()
    {
        if (analysisFinished || (engineMovePending && latestLines.Count > 0))
        {
            PlayEngineMove();
            return;
        }
        engineMovePending = true;
        UpdateButtons();
    }

    // Plays the waiting engine move, but a computer move no sooner than
    // MinimumAutoMoveMs after the position appeared (fast searches would
    // otherwise make the pieces jump faster than you can follow).
    private async void PlayEngineMoveSoon()
    {
        int version = positionVersion;
        int wait = ComputerToMove ? MinimumAutoMoveMs - (int)positionClock.ElapsedMilliseconds : 0;
        if (wait > 0) await Task.Delay(wait);

        if (version != positionVersion || !engineMovePending) return;   // position changed, or cancelled
        PlayEngineMove();
    }

    private void PlayEngineMove()
    {
        engineMovePending = false;
        if (latestLines.Count == 0) { UpdateButtons(); return; }

        board.MakeMove(latestLines[0].Moves[0]);
        PositionChanged();
    }

    private void UpdateButtons()
    {
        undoButton.Enabled = board.MoveCount > 0;
        engineMoveButton.Text = engineMovePending ? "Play now" : "Engine move";
        engineMoveButton.Enabled = status == GameStatus.InProgress
                                   && (!engineMovePending || latestLines.Count > 0);
    }
}
