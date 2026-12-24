public class Board
{
    private readonly char[] squares = new char[64];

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
    }

    // Copy constructor, used by Clone().
    private Board(Board other)
    {
        Array.Copy(other.squares, squares, squares.Length);
        WhiteToMove = other.WhiteToMove;
        history.AddRange(other.history);
    }

    // An independent copy: changing the copy never changes this board.
    // The UI hands a copy to the background search for exactly that reason.
    public Board Clone() => new Board(this);

    // Read-only access for the UI: the piece on a square ('.' = empty).
    public char PieceAt(int square) => squares[square];

    // Every move played with MakeMove, plus what it captured, so it can be undone.
    private readonly List<(string Move, char Captured)> history = new();

    public int MoveCount => history.Count;

    public string? LastMove => history.Count > 0 ? history[^1].Move : null;

    // Takes back the last move made with MakeMove. Returns false if there is none.
    public bool UndoMove()
    {
        if (history.Count == 0) return false;

        var (move, captured) = history[^1];
        history.RemoveAt(history.Count - 1);
        Undo(move, captured);
        return true;
    }

    // Legal moves of the piece on one square (used to highlight targets).
    public List<string> MovesFrom(int square) =>
        GenerateMoves().Where(m => ParseSquare(m[0..2]) == square).ToList();

    public static int Index(int file, int rank) => rank * 8 + file;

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

    public bool WhiteToMove { get; private set; } = true;

    // "e2" -> 12
    public static int ParseSquare(string square)
    {
        int file = square[0] - 'a';   // 'e' - 'a' = 4
        int rank = square[1] - '1';   // '2' - '1' = 1
        return Index(file, rank);
    }

    public bool MakeMove(string move)
    {
        if (!GenerateMoves().Contains(move)) return false;
        char captured = Play(move);
        history.Add((move, captured));
        return true;
    }

    private bool IsOwnPiece(char piece) => piece != '.' && char.IsUpper(piece) == WhiteToMove;

    private static readonly (int File, int Rank)[] KnightOffsets =
    {
        (1, 2), (2, 1), (2, -1), (1, -2),
        (-1, -2), (-2, -1), (-2, 1), (-1, 2)
    };

    private static readonly (int File, int Rank)[] Straight =
    { (0, 1), (1, 0), (0, -1), (-1, 0) };

    private static readonly (int File, int Rank)[] Diagonal =
        { (1, 1), (1, -1), (-1, -1), (-1, 1) };

    private static readonly (int File, int Rank)[] AllDirections =
        [.. Straight, .. Diagonal];

    // 12 -> "e2"
    public static string SquareName(int square) =>
        $"{(char)('a' + square % 8)}{square / 8 + 1}";

    private char Play(string move)
    {
        int from = ParseSquare(move[0..2]);
        int to = ParseSquare(move[2..4]);
        char captured = squares[to];          

        squares[to] = squares[from];
        squares[from] = '.';
        WhiteToMove = !WhiteToMove;
        return captured;
    }

    private void Undo(string move, char captured)
    {
        int from = ParseSquare(move[0..2]);
        int to = ParseSquare(move[2..4]);

        squares[from] = squares[to];
        squares[to] = captured;
        WhiteToMove = !WhiteToMove;
    }

    private bool CanCaptureKing()
    {
        int king = Array.IndexOf(squares, WhiteToMove ? 'k' : 'K');
        return GeneratePseudoMoves().Any(m => ParseSquare(m[2..4]) == king);
    }

    public bool InCheck()
    {
        WhiteToMove = !WhiteToMove;           // look from the opponent's side
        bool inCheck = CanCaptureKing();
        WhiteToMove = !WhiteToMove;
        return inCheck;
    }

    public List<string> GenerateMoves()
    {
        var legal = new List<string>();

        foreach (var move in GeneratePseudoMoves())
        {
            char captured = Play(move);       
            if (!CanCaptureKing()) legal.Add(move);
            Undo(move, captured);
        }
        return legal;
    }
    private List<string> GeneratePseudoMoves()
    {
        var moves = new List<string>();

        for (int from = 0; from < 64; from++)
        {
            if (!IsOwnPiece(squares[from])) continue;

            switch (char.ToUpper(squares[from]))
            {
                case 'N': AddMoves(moves, from, KnightOffsets, false); break;
                case 'K': AddMoves(moves, from, AllDirections, false); break;
                case 'B': AddMoves(moves, from, Diagonal, true); break;
                case 'R': AddMoves(moves, from, Straight, true); break;
                case 'Q': AddMoves(moves, from, AllDirections, true); break;
                case 'P': AddPawnMoves(moves, from); break;
            }
        }
        return moves;
    }

    private void AddMoves(List<string> moves, int from,
                        (int File, int Rank)[] directions, bool slides)
    {
        foreach (var direction in directions)
        {
            int file = from % 8;
            int rank = from / 8;

            do
            {
                file += direction.File;
                rank += direction.Rank;
                if (file < 0 || file > 7 || rank < 0 || rank > 7) break; // off board

                int to = Index(file, rank);
                if (IsOwnPiece(squares[to])) break;   // own piece blocks

                moves.Add(SquareName(from) + SquareName(to));

                if (squares[to] != '.') break;        // capture ends the slide
            }
            while (slides);
        }
    }

    private void AddPawnMoves(List<string> moves, int from)
    {
        int file = from % 8;
        int rank = from / 8;
        int direction = WhiteToMove ? 1 : -1;
        int startRank = WhiteToMove ? 1 : 6;
        int nextRank = rank + direction;

        if (nextRank < 0 || nextRank > 7) return;

        // Forward moves
        if (squares[Index(file, nextRank)] == '.')
        {
            moves.Add(SquareName(from) + SquareName(Index(file, nextRank)));

            if (rank == startRank && squares[Index(file, rank + 2 * direction)] == '.')
                moves.Add(SquareName(from) + SquareName(Index(file, rank + 2 * direction)));
        }

        // Captures: one file left or right
        foreach (int side in new[] { -1, 1 })
        {
            int targetFile = file + side;
            if (targetFile < 0 || targetFile > 7) continue;

            char target = squares[Index(targetFile, nextRank)];
            if (target != '.' && !IsOwnPiece(target))
                moves.Add(SquareName(from) + SquareName(Index(targetFile, nextRank)));
        }
    }

    public int Evaluate()
    {
        int score = 0;

        foreach (char piece in squares)
        {
            int value = char.ToUpper(piece) switch
            {
                'P' => 100,
                'N' => 320,
                'B' => 330,
                'R' => 500,
                'Q' => 900,
                _   => 0      // king or empty
            };
            score += char.IsUpper(piece) ? value : -value;
        }
        return WhiteToMove ? score : -score;
    }

    // Mate scores are counted from the root: being mated "now" (at the root)
    // is -MateScore, being mated after `ply` half-moves is -MateScore + ply.
    // So a faster mate is a bigger number for the winner, and the score alone
    // tells us how far away the mate is (needed for "mate in N").
    public const int MateScore = 100000;
    private const int Infinity = 1000000;

    // Negamax with alpha-beta.
    // Returns the score from the side to move's point of view together with
    // the principal variation (PV): the line both sides are expected to play.
    // ply = how many half-moves we are away from the root position.
    private (int Score, List<string> Line) Search(int depth, int ply, int alpha, int beta)
    {
        var moves = GenerateMoves();

        if (moves.Count == 0)                         // checkmate or stalemate
            return (InCheck() ? -MateScore + ply : 0, new List<string>());

        if (depth == 0)
            return (Evaluate(), new List<string>());

        var bestLine = new List<string>();

        foreach (var move in moves)
        {
            char captured = Play(move);
            var (childScore, childLine) = Search(depth - 1, ply + 1, -beta, -alpha);
            Undo(move, captured);
            int score = -childScore;

            if (score >= beta)                        // cut: opponent avoids this line
                return (beta, new List<string>());

            if (score > alpha)                        // new best move: keep its line
            {
                alpha = score;
                bestLine = [move, .. childLine];
            }
        }
        return (alpha, bestLine);
    }

    // Best score (side to move's point of view) and the principal variation.
    public (int Score, List<string> Line) FindBestLine(int depth) =>
        Search(depth, 0, -Infinity, Infinity);

    public string FindBestMove(int depth) =>
        FindBestLine(depth).Line.FirstOrDefault() ?? "";
}