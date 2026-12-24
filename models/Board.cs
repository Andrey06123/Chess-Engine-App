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

    // ---------------- castling rights ----------------
    // One bit each. A right is lost forever when the king or that rook moves
    // (or the rook is captured), even if it later comes back.
    private const int WhiteKingSide = 1, WhiteQueenSide = 2, BlackKingSide = 4, BlackQueenSide = 8;
    private int castlingRights;

    private static readonly int E1 = Index(4, 0), A1 = Index(0, 0), H1 = Index(7, 0);
    private static readonly int E8 = Index(4, 7), A8 = Index(0, 7), H8 = Index(7, 7);

    // castlingRights &= CastlingMask[from] & CastlingMask[to] after every move:
    // a move from or to a king/rook start square clears the rights that need it.
    private static readonly int[] CastlingMask = BuildCastlingMask();

    private static int[] BuildCastlingMask()
    {
        var mask = new int[64];
        Array.Fill(mask, 15);
        mask[Index(4, 0)] = ~(WhiteKingSide | WhiteQueenSide) & 15;   // e1
        mask[Index(0, 0)] = ~WhiteQueenSide & 15;                     // a1
        mask[Index(7, 0)] = ~WhiteKingSide & 15;                      // h1
        mask[Index(4, 7)] = ~(BlackKingSide | BlackQueenSide) & 15;   // e8
        mask[Index(0, 7)] = ~BlackQueenSide & 15;                     // a8
        mask[Index(7, 7)] = ~BlackKingSide & 15;                      // h8
        return mask;
    }

    // Is this a castling move? Only the king ever moves two files.
    private bool IsCastling(char piece, int from, int to) =>
        (piece == 'K' || piece == 'k') && Math.Abs(to - from) == 2;

    // Where the rook goes when castling: h-rook to f, a-rook to d.
    private static (int RookFrom, int RookTo) CastlingRook(int kingFrom, int kingTo) =>
        kingTo > kingFrom ? (kingFrom + 3, kingFrom + 1) : (kingFrom - 4, kingFrom - 1);

    // ---------------- en passant ----------------
    // After a pawn double step, the square it jumped over (e.g. e3 after
    // e2e4). The opponent may capture "in passing" onto it, but only on the
    // very next move. NoSquare when there is none.
    private const int NoSquare = -1;
    private int enPassantSquare = NoSquare;

    // A pawn moving diagonally onto the en passant square.
    private static bool IsEnPassant(char piece, int from, int to, int enPassant) =>
        (piece == 'P' || piece == 'p') && to == enPassant && from % 8 != to % 8;

    public Board() : this(StartFen) { }

    // Sets up any position from FEN, the standard text format, e.g.
    //   "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1"
    //   1. pieces, rank 8 first, digits = empty squares   2. side to move
    //   3. castling rights   4. en passant square   5. half-moves since capture/pawn move
    //   6. move number (ignored)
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

        // Castling: "KQkq", "-", ... A right only counts if king and rook
        // really stand on their start squares (protects against bad FENs).
        string castling = parts.Length > 2 ? parts[2] : "-";
        if (castling.Contains('K') && squares[E1] == 'K' && squares[H1] == 'R') castlingRights |= WhiteKingSide;
        if (castling.Contains('Q') && squares[E1] == 'K' && squares[A1] == 'R') castlingRights |= WhiteQueenSide;
        if (castling.Contains('k') && squares[E8] == 'k' && squares[H8] == 'r') castlingRights |= BlackKingSide;
        if (castling.Contains('q') && squares[E8] == 'k' && squares[A8] == 'r') castlingRights |= BlackQueenSide;

        // En passant square: "-" or e.g. "e3" (only possible on rank 3 or 6).
        string ep = parts.Length > 3 ? parts[3] : "-";
        if (ep.Length == 2 && ep[0] is >= 'a' and <= 'h' && ep[1] is '3' or '6')
            enPassantSquare = ParseSquare(ep);

        // Half-moves since the last capture or pawn move (for the 50-move rule).
        if (parts.Length > 4 && int.TryParse(parts[4], out int clock) && clock >= 0)
            halfmoveClock = clock;

        hash = ComputeHash();
    }

    // Copy constructor, used by Clone().
    private Board(Board other)
    {
        Array.Copy(other.squares, squares, squares.Length);
        WhiteToMove = other.WhiteToMove;
        whiteKing = other.whiteKing;
        blackKing = other.blackKing;
        castlingRights = other.castlingRights;
        enPassantSquare = other.enPassantSquare;
        halfmoveClock = other.halfmoveClock;
        hash = other.hash;
        UseNullMovePruning = other.UseNullMovePruning;
        UseLateMoveReductions = other.UseLateMoveReductions;
        history.AddRange(other.history);
        gameHashes.AddRange(other.gameHashes);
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

    // Bits 0-5: from, bits 6-11: to, bits 12-14: promotion piece (0 = none).
    private const int PromoteKnight = 1, PromoteBishop = 2, PromoteRook = 3, PromoteQueen = 4;
    private const string PromotionLetters = " nbrq";       // index = promotion code

    private static int Move(int from, int to, int promotion = 0) => from | (to << 6) | (promotion << 12);
    private static int From(int move) => move & 63;
    private static int To(int move) => (move >> 6) & 63;
    private static int Promotion(int move) => move >> 12;

    // The piece a promotion move creates, in the mover's colour.
    private static char PromotedPiece(int move, bool white)
    {
        char piece = PromotionLetters[Promotion(move)];
        return white ? char.ToUpper(piece) : piece;
    }

    // "e2e4", or "e7e8q" for a promotion (the same notation chess GUIs use).
    private static string MoveName(int move)
    {
        string name = SquareName(From(move)) + SquareName(To(move));
        return Promotion(move) == 0 ? name : name + PromotionLetters[Promotion(move)];
    }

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
        if (!HasLegalMove())
            return InCheck() ? GameStatus.Checkmate : GameStatus.Stalemate;

        if (halfmoveClock >= 100) return GameStatus.FiftyMoveDraw;

        // Third time this position appears: it happened twice before.
        // (Equal hash = same pieces, side to move, castling and en passant rights.)
        if (gameHashes.Count(h => h == hash) >= 2) return GameStatus.RepetitionDraw;

        return GameStatus.InProgress;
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
    private readonly record struct UndoInfo(char Captured, int CastlingRights, int EnPassant, int HalfmoveClock, ulong Hash);

    // ---------------- draw rules ----------------

    // Half-moves since the last capture or pawn move. At 100 (50 moves each)
    // the game is a draw. Also: positions before the last capture or pawn
    // move can never come back, so repetition checks only look that far.
    private int halfmoveClock;

    // Hashes of all positions of the game BEFORE the current one, oldest first.
    private readonly List<ulong> gameHashes = new();

    // Every move played with MakeMove, so it can be undone.
    private readonly List<(int Move, UndoInfo Undo)> history = new();

    public int MoveCount => history.Count;

    public string? LastMove => history.Count > 0 ? MoveName(history[^1].Move) : null;

    // "e2e4", "e1g1" (castling), "e7e8q" (promotion). A promotion written
    // without the piece letter ("e7e8") promotes to a queen.
    public bool MakeMove(string move)
    {
        var legal = LegalMoves();
        int wanted = legal.FirstOrDefault(m => MoveName(m) == move, NoMove);
        if (wanted == NoMove && move.Length == 4)
            wanted = legal.FirstOrDefault(m => MoveName(m) == move + "q", NoMove);
        if (wanted == NoMove) return false;

        gameHashes.Add(hash);
        history.Add((wanted, Play(wanted)));
        return true;
    }

    // Takes back the last move made with MakeMove. Returns false if there is none.
    public bool UndoMove()
    {
        if (history.Count == 0) return false;

        var (move, undo) = history[^1];
        history.RemoveAt(history.Count - 1);
        gameHashes.RemoveAt(gameHashes.Count - 1);
        Undo(move, undo);
        return true;
    }

    // Plays a move without checking it.
    private UndoInfo Play(int move)
    {
        int from = From(move), to = To(move);
        char piece = squares[from];

        // En passant: the captured pawn is NOT on the target square but
        // beside us, on our starting rank and the target's file.
        bool enPassant = IsEnPassant(piece, from, to, enPassantSquare);
        int capturedSquare = enPassant ? Index(to % 8, from / 8) : to;
        char captured = squares[capturedSquare];

        var undo = new UndoInfo(captured, castlingRights, enPassantSquare, halfmoveClock, hash);

        bool pawnMove = piece == 'P' || piece == 'p';
        halfmoveClock = pawnMove || captured != '.' ? 0 : halfmoveClock + 1;

        // Promotion: a different piece arrives than the pawn that left.
        char placed = Promotion(move) != 0 ? PromotedPiece(move, WhiteToMove) : piece;

        squares[capturedSquare] = '.';
        squares[to] = placed;
        squares[from] = '.';
        if (piece == 'K') whiteKing = to;
        else if (piece == 'k') blackKing = to;
        UpdateHash(piece, placed, from, to, captured, capturedSquare);

        if (IsCastling(piece, from, to))              // the rook jumps over the king
        {
            var (rookFrom, rookTo) = CastlingRook(from, to);
            char rook = squares[rookFrom];
            squares[rookTo] = rook;
            squares[rookFrom] = '.';
            hash ^= Key(rook, rookFrom) ^ Key(rook, rookTo);
        }

        int newRights = castlingRights & CastlingMask[from] & CastlingMask[to];
        hash ^= CastlingKeys[castlingRights] ^ CastlingKeys[newRights];
        castlingRights = newRights;

        // A pawn double step makes en passant possible for ONE move:
        // remember the square it jumped over. Any other move clears it.
        if (enPassantSquare != NoSquare) hash ^= EnPassantKeys[enPassantSquare % 8];
        bool doubleStep = pawnMove && Math.Abs(to - from) == 16;
        enPassantSquare = doubleStep ? (from + to) / 2 : NoSquare;
        if (enPassantSquare != NoSquare) hash ^= EnPassantKeys[enPassantSquare % 8];

        WhiteToMove = !WhiteToMove;
        return undo;
    }

    private void Undo(int move, UndoInfo undo)
    {
        int from = From(move), to = To(move);

        // After a promotion a queen (etc.) stands on `to`, but a pawn goes back.
        // WhiteToMove is still the opponent's turn here, so the mover is !WhiteToMove.
        char piece = Promotion(move) != 0 ? (WhiteToMove ? 'p' : 'P') : squares[to];

        squares[from] = piece;
        if (IsEnPassant(piece, from, to, undo.EnPassant))
        {
            squares[to] = '.';
            squares[Index(to % 8, from / 8)] = undo.Captured;   // the pawn comes back beside us
        }
        else
        {
            squares[to] = undo.Captured;
        }
        if (piece == 'K') whiteKing = from;
        else if (piece == 'k') blackKing = from;

        if (IsCastling(piece, from, to))              // put the rook back too
        {
            var (rookFrom, rookTo) = CastlingRook(from, to);
            squares[rookFrom] = squares[rookTo];
            squares[rookTo] = '.';
        }

        castlingRights = undo.CastlingRights;
        enPassantSquare = undo.EnPassant;
        halfmoveClock = undo.HalfmoveClock;
        hash = undo.Hash;
        WhiteToMove = !WhiteToMove;
    }

    // ---------------- null move (search only) ----------------

    // The side to move "passes". Not a legal chess move: the search uses it
    // to ask "what if the opponent could move twice?" (null-move pruning).
    private (int EnPassant, int HalfmoveClock, ulong Hash) PlayNullMove()
    {
        var saved = (enPassantSquare, halfmoveClock, hash);
        halfmoveClock = 0;                            // repetition checks must not look back past a pass
        if (enPassantSquare != NoSquare)              // a pass also ends the en passant chance
        {
            hash ^= EnPassantKeys[enPassantSquare % 8];
            enPassantSquare = NoSquare;
        }
        hash ^= BlackToMoveKey;
        WhiteToMove = !WhiteToMove;
        return saved;
    }

    private void UndoNullMove((int EnPassant, int HalfmoveClock, ulong Hash) saved)
    {
        enPassantSquare = saved.EnPassant;
        halfmoveClock = saved.HalfmoveClock;
        hash = saved.Hash;
        WhiteToMove = !WhiteToMove;
    }

    // Does this side have anything besides king and pawns?
    private bool HasPieces(bool white)
    {
        foreach (char piece in squares)
            if (piece != '.' && char.IsUpper(piece) == white && "NBRQnbrq".Contains(piece))
                return true;
        return false;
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
