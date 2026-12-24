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

    private Board? position;
    private bool flipped;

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
        set { position = value; Invalidate(); }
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
        for (int square = 0; square < 64; square++)
            DrawPiece(g, position.PieceAt(square), SquareRect(square));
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
