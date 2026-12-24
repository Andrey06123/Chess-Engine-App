// Move generation and attack detection.
//
// Speed ideas used here:
//  - Moves are ints and are written into a reusable int[] buffer: no allocation.
//  - Knight/king targets and sliding rays are computed ONCE for all 64 squares
//    (static tables), so generating them is just reading a list.
//  - "Is my king attacked?" is answered by looking OUT from the king square
//    (along rays, knight jumps, pawn diagonals) instead of generating all of
//    the opponent's moves. That is the biggest win: legality checks used to
//    cost a whole move generation each.
public partial class Board
{
    private static readonly (int File, int Rank)[] KnightOffsets =
    {
        (1, 2), (2, 1), (2, -1), (1, -2),
        (-1, -2), (-2, -1), (-2, 1), (-1, 2)
    };

    private static readonly (int File, int Rank)[] Straight =
        { (0, 1), (1, 0), (0, -1), (-1, 0) };

    private static readonly (int File, int Rank)[] Diagonal =
        { (1, 1), (1, -1), (-1, -1), (-1, 1) };

    // Directions 0-3 are straight (rook), 4-7 are diagonal (bishop).
    private static readonly (int File, int Rank)[] AllDirections =
        [.. Straight, .. Diagonal];

    // KnightTargets[sq] = squares a knight on sq can jump to. Same for the king.
    private static readonly int[][] KnightTargets = BuildJumps(KnightOffsets);
    private static readonly int[][] KingTargets = BuildJumps(AllDirections);

    // Rays[sq][dir] = squares from sq outwards in direction dir, nearest first.
    private static readonly int[][][] Rays = BuildRays();

    private static int[][] BuildJumps((int File, int Rank)[] offsets)
    {
        var table = new int[64][];
        for (int sq = 0; sq < 64; sq++)
        {
            var targets = new List<int>();
            foreach (var (df, dr) in offsets)
            {
                int file = sq % 8 + df, rank = sq / 8 + dr;
                if (file is >= 0 and <= 7 && rank is >= 0 and <= 7)
                    targets.Add(Index(file, rank));
            }
            table[sq] = targets.ToArray();
        }
        return table;
    }

    private static int[][][] BuildRays()
    {
        var table = new int[64][][];
        for (int sq = 0; sq < 64; sq++)
        {
            table[sq] = new int[8][];
            for (int dir = 0; dir < 8; dir++)
            {
                var ray = new List<int>();
                int file = sq % 8, rank = sq / 8;
                while (true)
                {
                    file += AllDirections[dir].File;
                    rank += AllDirections[dir].Rank;
                    if (file < 0 || file > 7 || rank < 0 || rank > 7) break;
                    ray.Add(Index(file, rank));
                }
                table[sq][dir] = ray.ToArray();
            }
        }
        return table;
    }

    private bool IsOwnPiece(char piece) => piece != '.' && char.IsUpper(piece) == WhiteToMove;

    private bool IsEnemyPiece(char piece) => piece != '.' && char.IsUpper(piece) != WhiteToMove;

    // ---------------- attack detection ----------------

    // Is `square` attacked by a piece of the given colour?
    private bool IsAttacked(int square, bool byWhite)
    {
        char pawn = byWhite ? 'P' : 'p', knight = byWhite ? 'N' : 'n', king = byWhite ? 'K' : 'k';
        char bishop = byWhite ? 'B' : 'b', rook = byWhite ? 'R' : 'r', queen = byWhite ? 'Q' : 'q';

        // A white pawn captures upwards, so it attacks us from one rank BELOW.
        int file = square % 8, rank = square / 8;
        int pawnRank = byWhite ? rank - 1 : rank + 1;
        if (pawnRank is >= 0 and <= 7)
        {
            if (file > 0 && squares[Index(file - 1, pawnRank)] == pawn) return true;
            if (file < 7 && squares[Index(file + 1, pawnRank)] == pawn) return true;
        }

        foreach (int t in KnightTargets[square])
            if (squares[t] == knight) return true;

        foreach (int t in KingTargets[square])
            if (squares[t] == king) return true;

        for (int dir = 0; dir < 8; dir++)
        {
            char slider = dir < 4 ? rook : bishop;
            foreach (int t in Rays[square][dir])
            {
                char piece = squares[t];
                if (piece == '.') continue;                 // empty: keep looking
                if (piece == slider || piece == queen) return true;
                break;                                      // anything else blocks the ray
            }
        }
        return false;
    }

    // After Play(move): did the side that just moved leave its own king in check?
    private bool MoverInCheck() =>
        WhiteToMove ? IsAttacked(blackKing, byWhite: true)
                    : IsAttacked(whiteKing, byWhite: false);

    // ---------------- move generation ----------------

    // Writes all pseudo-legal moves (they may leave the own king in check)
    // into `moves` and returns how many there are.
    // capturesOnly = true is used later by the quiescence search.
    private int GeneratePseudoMoves(int[] moves, bool capturesOnly = false)
    {
        int count = 0;

        for (int from = 0; from < 64; from++)
        {
            char piece = squares[from];
            if (!IsOwnPiece(piece)) continue;

            switch (char.ToUpper(piece))
            {
                case 'N': count = AddJumps(moves, count, from, KnightTargets[from], capturesOnly); break;
                case 'K':
                    count = AddJumps(moves, count, from, KingTargets[from], capturesOnly);
                    if (!capturesOnly) count = AddCastling(moves, count, from);
                    break;
                case 'B': count = AddSlides(moves, count, from, 4, 8, capturesOnly); break;
                case 'R': count = AddSlides(moves, count, from, 0, 4, capturesOnly); break;
                case 'Q': count = AddSlides(moves, count, from, 0, 8, capturesOnly); break;
                case 'P': count = AddPawnMoves(moves, count, from, capturesOnly); break;
            }
        }
        return count;
    }

    private int AddJumps(int[] moves, int count, int from, int[] targets, bool capturesOnly)
    {
        foreach (int to in targets)
        {
            char target = squares[to];
            if (IsOwnPiece(target)) continue;
            if (capturesOnly && target == '.') continue;
            moves[count++] = Move(from, to);
        }
        return count;
    }

    private int AddSlides(int[] moves, int count, int from, int firstDir, int endDir, bool capturesOnly)
    {
        for (int dir = firstDir; dir < endDir; dir++)
        {
            foreach (int to in Rays[from][dir])
            {
                char target = squares[to];
                if (target == '.')
                {
                    if (!capturesOnly) moves[count++] = Move(from, to);
                    continue;
                }
                if (IsEnemyPiece(target)) moves[count++] = Move(from, to);
                break;                                      // any piece ends the slide
            }
        }
        return count;
    }

    // Castling is written as the king's move: e1g1, e1c1, e8g8, e8c8.
    // Conditions:
    //  - the right still exists (so king and rook have never moved)
    //  - the squares between king and rook are empty
    //  - the king is not in check, and does not pass over an attacked square
    // The square the king lands on is checked afterwards, like for every move.
    private int AddCastling(int[] moves, int count, int from)
    {
        bool white = WhiteToMove;
        if (from != (white ? E1 : E8)) return count;

        int kingSide = white ? WhiteKingSide : BlackKingSide;
        int queenSide = white ? WhiteQueenSide : BlackQueenSide;
        if ((castlingRights & (kingSide | queenSide)) == 0) return count;

        bool enemy = !white;
        if (IsAttacked(from, enemy)) return count;            // no castling out of check

        if ((castlingRights & kingSide) != 0
            && squares[from + 1] == '.' && squares[from + 2] == '.'
            && !IsAttacked(from + 1, enemy))
            moves[count++] = Move(from, from + 2);

        if ((castlingRights & queenSide) != 0
            && squares[from - 1] == '.' && squares[from - 2] == '.' && squares[from - 3] == '.'
            && !IsAttacked(from - 1, enemy))
            moves[count++] = Move(from, from - 2);

        return count;
    }

    private int AddPawnMoves(int[] moves, int count, int from, bool capturesOnly)
    {
        int file = from % 8;
        int rank = from / 8;
        int direction = WhiteToMove ? 1 : -1;
        int startRank = WhiteToMove ? 1 : 6;
        int nextRank = rank + direction;

        if (nextRank < 0 || nextRank > 7) return count;   // can't happen: pawns promote
        bool promotes = nextRank == (WhiteToMove ? 7 : 0);

        // Forward moves. In the quiescence search (capturesOnly) a promotion
        // still counts as "noisy": it changes the material a lot.
        if (squares[Index(file, nextRank)] == '.' && (!capturesOnly || promotes))
        {
            count = AddPawnMove(moves, count, from, Index(file, nextRank), promotes, capturesOnly);

            if (!capturesOnly && rank == startRank && squares[Index(file, rank + 2 * direction)] == '.')
                moves[count++] = Move(from, Index(file, rank + 2 * direction));
        }

        // Captures: one file left or right
        for (int side = -1; side <= 1; side += 2)
        {
            int targetFile = file + side;
            if (targetFile < 0 || targetFile > 7) continue;

            int to = Index(targetFile, nextRank);
            if (IsEnemyPiece(squares[to]) || to == enPassantSquare)   // normal or en passant capture
                count = AddPawnMove(moves, count, from, to, promotes, capturesOnly);
        }
        return count;
    }

    // A pawn move onto the last rank becomes four moves: =Q, =R, =B, =N.
    // The quiescence search (queenOnly) only looks at the queen: the
    // under-promotions almost never matter there and would cost time.
    private static int AddPawnMove(int[] moves, int count, int from, int to, bool promotes, bool queenOnly)
    {
        if (!promotes)
        {
            moves[count++] = Move(from, to);
            return count;
        }

        moves[count++] = Move(from, to, PromoteQueen);
        if (queenOnly) return count;
        moves[count++] = Move(from, to, PromoteRook);
        moves[count++] = Move(from, to, PromoteBishop);
        moves[count++] = Move(from, to, PromoteKnight);
        return count;
    }

    // All legal moves (only used outside the search, so a new array is fine).
    private List<int> LegalMoves()
    {
        var buffer = new int[256];
        int count = GeneratePseudoMoves(buffer);
        var legal = new List<int>(count);

        for (int i = 0; i < count; i++)
        {
            var undo = Play(buffer[i]);
            if (!MoverInCheck()) legal.Add(buffer[i]);
            Undo(buffer[i], undo);
        }
        return legal;
    }

    // Stops at the first legal move: much cheaper than generating all of them.
    // The search passes its own buffer to avoid allocating.
    private bool HasLegalMove(int[]? buffer = null)
    {
        buffer ??= new int[256];
        int count = GeneratePseudoMoves(buffer);

        for (int i = 0; i < count; i++)
        {
            var undo = Play(buffer[i]);
            bool legal = !MoverInCheck();
            Undo(buffer[i], undo);
            if (legal) return true;
        }
        return false;
    }
}
