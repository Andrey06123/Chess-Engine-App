// The Board class is split over several files ("partial class"):
//   Board.cs          position, making/undoing moves, the public API for the UI
//   Board.MoveGen.cs  move generation and attack detection
//   Board.Eval.cs     evaluation
//   Board.Search.cs   search and analysis
//   Board.Hash.cs     Zobrist hash of the position (used for move ordering)
//
// Inside the engine a move is an int: from | (to << 6).  "e2e4" = 12 | (28 << 6).
// Ints are much faster than strings: no allocation, no parsing. Strings like
// "e2e4" are only used at the edges (MakeMove, GenerateMoves, analysis lines).
public partial class Board
{
    private readonly char[] squares = new char[64];

    // Where the kings are, so the check test doesn't have to search for them.
    private int whiteKing;
    private int blackKing;

    public bool WhiteToMove { get; private set; } = true;

    public Board()
    {
        Array.Fill(squares, '.');          // 1. empty the board

        string backRank = "RNBQKBNR";      // 2. pieces from a to h

        for (int file = 0; file < 8; file++)
        {
            squares[Index(file, 0)] = backRank[file];               // White pieces
            squares[Index(file, 1)] = 'P';                          // White pawns
            squares[Index(file, 6)] = 'p';                          // Black pawns
            squares[Index(file, 7)] = char.ToLower(backRank[file]); // Black pieces
        }

        whiteKing = Index(4, 0);           // e1
        blackKing = Index(4, 7);           // e8
        hash = ComputeHash();
    }

    // Copy constructor, used by Clone().
    private Board(Board other)
    {
        Array.Copy(other.squares, squares, squares.Length);
        WhiteToMove = other.WhiteToMove;
        whiteKing = other.whiteKing;
        blackKing = other.blackKing;
        hash = other.hash;
        history.AddRange(other.history);
    }

    // An independent copy: changing the copy never changes this board.
    // The UI hands a copy to the background search for exactly that reason.
    public Board Clone() => new Board(this);

    // ---------------- squares and moves ----------------

    public static int Index(int file, int rank) => rank * 8 + file;

    // "e2" -> 12
    public static int ParseSquare(string square)
    {
        int file = square[0] - 'a';   // 'e' - 'a' = 4
        int rank = square[1] - '1';   // '2' - '1' = 1
        return Index(file, rank);
    }

    // 12 -> "e2"
    public static string SquareName(int square) =>
        $"{(char)('a' + square % 8)}{square / 8 + 1}";

    private static int Move(int from, int to) => from | (to << 6);
    private static int From(int move) => move & 63;
    private static int To(int move) => move >> 6;

    private static string MoveName(int move) => SquareName(From(move)) + SquareName(To(move));

    private static List<string> MoveNames(IEnumerable<int> moves) => moves.Select(MoveName).ToList();

    // ---------------- read-only access for the UI ----------------

    // The piece on a square ('.' = empty).
    public char PieceAt(int square) => squares[square];

    // Square of the side to move's king.
    public int KingSquare() => WhiteToMove ? whiteKing : blackKing;

    public bool InCheck() => IsAttacked(KingSquare(), byWhite: !WhiteToMove);

    // Is the game over, and how?
    public GameStatus GetStatus()
    {
        if (HasLegalMove()) return GameStatus.InProgress;
        return InCheck() ? GameStatus.Checkmate : GameStatus.Stalemate;
    }

    // All legal moves as text, e.g. "e2e4".
    public List<string> GenerateMoves() => MoveNames(LegalMoves());

    // Legal moves of the piece on one square (used to highlight targets).
    public List<string> MovesFrom(int square) =>
        MoveNames(LegalMoves().Where(m => From(m) == square));

    public void Print()
    {
        for (int rank = 7; rank >= 0; rank--)   // top row first
        {
            Console.Write($"{rank + 1}  ");
            for (int file = 0; file < 8; file++)
                Console.Write($"{squares[Index(file, rank)]} ");
            Console.WriteLine();
        }
        Console.WriteLine("\n   a b c d e f g h");
    }

    // ---------------- playing moves ----------------

    // Every move played with MakeMove, plus what it captured, so it can be undone.
    private readonly List<(int Move, char Captured)> history = new();

    public int MoveCount => history.Count;

    public string? LastMove => history.Count > 0 ? MoveName(history[^1].Move) : null;

    public bool MakeMove(string move)
    {
        if (move.Length != 4) return false;

        int wanted = Move(ParseSquare(move[0..2]), ParseSquare(move[2..4]));
        if (!LegalMoves().Contains(wanted)) return false;

        char captured = Play(wanted);
        history.Add((wanted, captured));
        return true;
    }

    // Takes back the last move made with MakeMove. Returns false if there is none.
    public bool UndoMove()
    {
        if (history.Count == 0) return false;

        var (move, captured) = history[^1];
        history.RemoveAt(history.Count - 1);
        Undo(move, captured);
        return true;
    }

    // Plays a move without checking it. Returns the captured piece ('.' if none).
    private char Play(int move)
    {
        int from = From(move), to = To(move);
        char piece = squares[from];
        char captured = squares[to];

        squares[to] = piece;
        squares[from] = '.';
        if (piece == 'K') whiteKing = to;
        else if (piece == 'k') blackKing = to;

        UpdateHash(piece, from, to, captured);
        WhiteToMove = !WhiteToMove;
        return captured;
    }

    private void Undo(int move, char captured)
    {
        int from = From(move), to = To(move);
        char piece = squares[to];

        squares[from] = piece;
        squares[to] = captured;
        if (piece == 'K') whiteKing = from;
        else if (piece == 'k') blackKing = from;

        UpdateHash(piece, from, to, captured);
        WhiteToMove = !WhiteToMove;
    }
}
