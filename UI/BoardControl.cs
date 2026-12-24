using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace ChessEngine;

// Draws a chess position. It only READS the board (PieceAt); it never changes it.
public class BoardControl : Control
{
    private static readonly Color LightSquare = Color.FromArgb(240, 217, 181);
    private static readonly Color DarkSquare = Color.FromArgb(181, 136, 99);

    // Solid ("black") glyphs are used as the body of every piece, and the
    // outline ("white") glyphs draw the details on top of White's pieces.
    private static readonly Dictionary<char, (string Solid, string Outline)> Glyphs = new()
    {
        ['K'] = ("\u265A", "\u2654"),
        ['Q'] = ("\u265B", "\u2655"),
        ['R'] = ("\u265C", "\u2656"),
        ['B'] = ("\u265D", "\u2657"),
        ['N'] = ("\u265E", "\u2658"),
        ['P'] = ("\u265F", "\u2659"),
    };

    private static readonly FontFamily PieceFont = new("Segoe UI Symbol");

    private static readonly Color SelectedTint = Color.FromArgb(130, 255, 255, 80);
    private static readonly Color LastMoveTint = Color.FromArgb(90, 255, 235, 60);
    private static readonly Color TargetMark = Color.FromArgb(110, 30, 30, 30);
    private static readonly Color CheckTint = Color.FromArgb(150, 230, 40, 40);

    private Board? position;
    private bool flipped;

    private int selected = -1;                     // selected square, -1 = none
    private List<string> targets = new();          // legal moves of the selected piece

    // Raised when the user picks a legal move, e.g. "e2e4".
    // The control does NOT play the move: the form decides what to do with it.
    public event Action<string>? MoveChosen;

    public BoardControl()
    {
        DoubleBuffered = true;   // draw off-screen first: no flicker
        ResizeRedraw = true;     // repaint when the size changes
    }

    // The position to show. The form owns the Board; we only look at it.
    // [DesignerSerializationVisibility(Hidden)]: set at runtime, never saved by the designer.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Board? Position
    {
        get => position;
        set { position = value; ClearSelection(); }
    }

    // Call after the shown Board changed (a move was made or undone).
    public void PositionChanged() => ClearSelection();

    private void ClearSelection()
    {
        selected = -1;
        targets = new();
        Invalidate();
    }

    // false = White at the bottom, true = Black at the bottom.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Flipped
    {
        get => flipped;
        set { flipped = value; Invalidate(); }
    }

    // ---------- geometry: board squares <-> screen pixels ----------

    private int SquareSize => Math.Max(1, Math.Min(ClientSize.Width, ClientSize.Height) / 8);

    // Top-left corner of the board, so the board is centred in the control.
    private Point Origin => new((ClientSize.Width - 8 * SquareSize) / 2,
                                (ClientSize.Height - 8 * SquareSize) / 2);

    // Column (0 = left) and row (0 = top) on screen for a square index.
    private (int Col, int Row) ScreenCell(int square)
    {
        int file = square % 8, rank = square / 8;
        return flipped ? (7 - file, rank) : (file, 7 - rank);
    }

    private Rectangle SquareRect(int square)
    {
        var (col, row) = ScreenCell(square);
        int size = SquareSize;
        return new Rectangle(Origin.X + col * size, Origin.Y + row * size, size, size);
    }

    // Square under a screen point, or -1 outside the board.
    private int SquareAt(Point p)
    {
        int size = SquareSize;
        int x = p.X - Origin.X, y = p.Y - Origin.Y;
        if (x < 0 || y < 0 || x >= 8 * size || y >= 8 * size) return -1;

        int col = x / size, row = y / size;
        int file = flipped ? 7 - col : col;
        int rank = flipped ? row : 7 - row;
        return Board.Index(file, rank);
    }

    // ---------- promotion ----------

    // Pops up when a pawn reaches the last rank, so the user picks the new piece.
    private readonly ContextMenuStrip promotionMenu = new()
    {
        ShowImageMargin = false,
        Font = new Font("Segoe UI Symbol", 13f),
    };

    private static readonly Dictionary<char, string> PieceNames = new()
    {
        ['q'] = "Queen", ['r'] = "Rook", ['b'] = "Bishop", ['n'] = "Knight",
    };

    private void ShowPromotionMenu(List<string> choices, Point location)
    {
        bool white = position!.WhiteToMove;
        promotionMenu.Items.Clear();

        foreach (string move in choices)                  // queen first
        {
            char letter = move[4];                        // "e7e8q" -> 'q'
            var (solid, outline) = Glyphs[char.ToUpper(letter)];
            var item = new ToolStripMenuItem($"{(white ? outline : solid)}  {PieceNames[letter]}");
            item.Click += (_, _) =>
            {
                ClearSelection();
                MoveChosen?.Invoke(move);
            };
            promotionMenu.Items.Add(item);
        }
        promotionMenu.Show(this, location);               // closing it without a choice cancels
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) promotionMenu.Dispose();
        base.Dispose(disposing);
    }

    // ---------- mouse ----------

    // First click selects one of your pieces; second click on a highlighted
    // square plays the move. Clicking anywhere else changes or clears the selection.
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (position == null || e.Button != MouseButtons.Left) return;

        int square = SquareAt(e.Location);
        if (square < 0) { ClearSelection(); return; }

        // Moves of the selected piece that end on the clicked square.
        // Usually one; four for a promotion (e7e8q, e7e8r, e7e8b, e7e8n).
        var choices = targets.Where(m => Board.ParseSquare(m[2..4]) == square).ToList();
        if (choices.Count == 1)
        {
            ClearSelection();
            MoveChosen?.Invoke(choices[0]);
            return;
        }
        if (choices.Count > 1)
        {
            ShowPromotionMenu(choices, e.Location);
            return;
        }

        char piece = position.PieceAt(square);
        bool ownPiece = piece != '.' && char.IsUpper(piece) == position.WhiteToMove;

        if (ownPiece && square != selected)
        {
            selected = square;
            targets = position.MovesFrom(square);
            Invalidate();
        }
        else
        {
            ClearSelection();
        }
    }

    // ---------- drawing ----------

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using var lightBrush = new SolidBrush(LightSquare);
        using var darkBrush = new SolidBrush(DarkSquare);

        for (int square = 0; square < 64; square++)
            g.FillRectangle(IsLight(square) ? lightBrush : darkBrush, SquareRect(square));

        DrawCoordinates(g);

        if (position == null) return;

        DrawHighlights(g);

        for (int square = 0; square < 64; square++)
            DrawPiece(g, position.PieceAt(square), SquareRect(square));

        DrawTargets(g);
    }

    // Last move and selected square: a transparent colour over the square.
    private void DrawHighlights(Graphics g)
    {
        if (position!.LastMove is string last)
        {
            using var tint = new SolidBrush(LastMoveTint);
            g.FillRectangle(tint, SquareRect(Board.ParseSquare(last[0..2])));
            g.FillRectangle(tint, SquareRect(Board.ParseSquare(last[2..4])));
        }
        if (selected >= 0)
        {
            using var tint = new SolidBrush(SelectedTint);
            g.FillRectangle(tint, SquareRect(selected));
        }
        if (position.InCheck() && position.KingSquare() is int king and >= 0)
        {
            using var tint = new SolidBrush(CheckTint);   // king in check (or mated): red
            g.FillRectangle(tint, SquareRect(king));
        }
    }

    // Legal targets: a dot on an empty square, a ring around a capturable piece.
    private void DrawTargets(Graphics g)
    {
        using var dot = new SolidBrush(TargetMark);
        using var ring = new Pen(TargetMark, Math.Max(2f, SquareSize / 12f));

        // Distinct: the four promotion moves share one target square.
        foreach (int to in targets.Select(m => Board.ParseSquare(m[2..4])).Distinct())
        {
            var rect = SquareRect(to);

            if (position!.PieceAt(to) == '.')
            {
                int d = rect.Width / 3;
                g.FillEllipse(dot, rect.X + (rect.Width - d) / 2, rect.Y + (rect.Height - d) / 2, d, d);
            }
            else
            {
                var r = rect;
                r.Inflate(-(int)ring.Width, -(int)ring.Width);
                g.DrawEllipse(ring, r);
            }
        }
    }

    // a1 is a dark square: (file + rank) even = dark.
    private static bool IsLight(int square) => (square % 8 + square / 8) % 2 == 1;

    // File letters along the bottom row, rank numbers along the left column.
    private void DrawCoordinates(Graphics g)
    {
        using var font = new Font("Segoe UI", Math.Max(7f, SquareSize * 0.16f), FontStyle.Bold, GraphicsUnit.Pixel);
        using var onLight = new SolidBrush(DarkSquare);
        using var onDark = new SolidBrush(LightSquare);

        for (int square = 0; square < 64; square++)
        {
            var (col, row) = ScreenCell(square);
            var rect = SquareRect(square);
            var brush = IsLight(square) ? onLight : onDark;

            if (row == 7)   // bottom row: file letter in the bottom-right corner
            {
                string letter = ((char)('a' + square % 8)).ToString();
                var size = g.MeasureString(letter, font);
                g.DrawString(letter, font, brush, rect.Right - size.Width, rect.Bottom - size.Height);
            }
            if (col == 0)   // left column: rank number in the top-left corner
                g.DrawString((square / 8 + 1).ToString(), font, brush, rect.X + 1, rect.Y + 1);
        }
    }

    private static void DrawPiece(Graphics g, char piece, Rectangle rect)
    {
        if (piece == '.') return;

        var (solid, outline) = Glyphs[char.ToUpper(piece)];
        bool white = char.IsUpper(piece);
        float emSize = rect.Height * 0.78f;

        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };

        // The glyph as a shape (GraphicsPath), so we can fill it with any colour.
        using var body = new GraphicsPath();
        body.AddString(solid, PieceFont, (int)FontStyle.Regular, emSize, rect, format);

        if (white)
        {
            g.FillPath(Brushes.White, body);                 // white body...
            using var details = new GraphicsPath();
            details.AddString(outline, PieceFont, (int)FontStyle.Regular, emSize, rect, format);
            g.FillPath(Brushes.Black, details);              // ...with black outline and details
        }
        else
        {
            g.FillPath(Brushes.Black, body);
        }
    }
}
