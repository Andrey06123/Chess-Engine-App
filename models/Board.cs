// The Board class is split over several files ("partial class"):
//   Board.cs          position, FEN, making/undoing moves, the public API for the UI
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
    public const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";

    private readonly char[] squares = new char[64];

    // Where the kings are, so the check test doesn't have to search for them.
    private int whiteKing;
    private int blackKing;

    public bool WhiteToMove { get; private set; } = true;

    public Board() : this(StartFen) { }

    // Sets up any position from FEN, the standard text format, e.g.
    //   "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1"
    //   1. pieces, rank 8 first, digits = empty squares   2. side to move
    //   3. castling rights   4. en passant square   5./6. move counters (ignored)
    public Board(string fen)
    {
        string[] parts = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) throw new ArgumentException("FEN needs at least pieces and side to move", nameof(fen));

        Array.Fill(squares, '.');
        int rank = 7, file = 0;
        foreach (char c in parts[0])
        {
            if (c == '/') { rank--; file = 0; }
            else if (char.IsDigit(c)) file += c - '0';
            else
            {
                if ("PNBRQKpnbrqk".IndexOf(c) < 0 || rank < 0 || file > 7)
                    throw new ArgumentException($"Bad FEN piece placement: {parts[0]}", nameof(fen));
                squares[Index(file++, rank)] = c;
            }
        }

        WhiteToMove = parts[1] == "w";

        whiteKing = Array.IndexOf(squares, 'K');
        blackKing = Array.IndexOf(squares, 'k');
        if (whiteKing < 0 || blackKing < 0)
            throw new ArgumentException("FEN must have both kings", nameof(fen));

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
    private static int To(int move) => (move >> 6) & 63;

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

    // Everything Play() changes that Undo() cannot work out from the move alone.
    // Undo simply puts these values back.
    private readonly record struct UndoInfo(char Captured, ulong Hash);

    // Every move played with MakeMove, so it can be undone.
    private readonly List<(int Move, UndoInfo Undo)> history = new();

    public int MoveCount => history.Count;

    public string? LastMove => history.Count > 0 ? MoveName(history[^1].Move) : null;

    public bool MakeMove(string move)
    {
        int wanted = LegalMoves().FirstOrDefault(m => MoveName(m) == move, NoMove);
        if (wanted == NoMove) return false;

        history.Add((wanted, Play(wanted)));
        return true;
    }

    // Takes back the last move made with MakeMove. Returns false if there is none.
    public bool UndoMove()
    {
        if (history.Count == 0) return false;

        var (move, undo) = history[^1];
        history.RemoveAt(history.Count - 1);
        Undo(move, undo);
        return true;
    }

    // Plays a move without checking it.
    private UndoInfo Play(int move)
    {
        int from = From(move), to = To(move);
        char piece = squares[from];
        char captured = squares[to];
        var undo = new UndoInfo(captured, hash);

        squares[to] = piece;
        squares[from] = '.';
        if (piece == 'K') whiteKing = to;
        else if (piece == 'k') blackKing = to;

        UpdateHash(piece, from, to, captured);
        WhiteToMove = !WhiteToMove;
        return undo;
    }

    private void Undo(int move, UndoInfo undo)
    {
        int from = From(move), to = To(move);
        char piece = squares[to];

        squares[from] = piece;
        squares[to] = undo.Captured;
        if (piece == 'K') whiteKing = from;
        else if (piece == 'k') blackKing = from;

        hash = undo.Hash;
        WhiteToMove = !WhiteToMove;
    }

    // ---------------- perft ----------------

    // Perft ("performance test") counts every legal move sequence of the given
    // length. The counts for standard test positions are published, so if ours
    // match, the move generator (including all special moves) is correct.
    public long Perft(int depth)
    {
        var buffers = new int[depth + 1][];
        for (int i = 0; i <= depth; i++) buffers[i] = new int[256];
        return Perft(depth, buffers);
    }

    private long Perft(int depth, int[][] buffers)
    {
        if (depth == 0) return 1;

        int[] moves = buffers[depth];
        int count = GeneratePseudoMoves(moves);
        long nodes = 0;

        for (int i = 0; i < count; i++)
        {
            var undo = Play(moves[i]);
            if (!MoverInCheck()) nodes += Perft(depth - 1, buffers);
            Undo(moves[i], undo);
        }
        return nodes;
    }
}
