// Evaluation: how good is the position, without searching?
//
// Score = material + piece-square tables (PST).
// A PST gives every piece a bonus or penalty for the square it stands on:
// knights belong in the centre, pawns get better as they advance, rooks like
// the 7th rank, the king hides in the middlegame and comes out in the endgame.
// The values are the well-known "Simplified Evaluation Function" tables
// (Tomasz Michniewski), in centipawns.
//
// Tables are written as you see the board from White's side: the first row
// is rank 8, the last row is rank 1. Black uses the same tables mirrored.
public partial class Board
{
    private static readonly int[] PawnTable =
    {
          0,   0,   0,   0,   0,   0,   0,   0,
         50,  50,  50,  50,  50,  50,  50,  50,
         10,  10,  20,  30,  30,  20,  10,  10,
          5,   5,  10,  25,  25,  10,   5,   5,
          0,   0,   0,  20,  20,   0,   0,   0,
          5,  -5, -10,   0,   0, -10,  -5,   5,
          5,  10,  10, -20, -20,  10,  10,   5,
          0,   0,   0,   0,   0,   0,   0,   0,
    };

    private static readonly int[] KnightTable =
    {
        -50, -40, -30, -30, -30, -30, -40, -50,
        -40, -20,   0,   0,   0,   0, -20, -40,
        -30,   0,  10,  15,  15,  10,   0, -30,
        -30,   5,  15,  20,  20,  15,   5, -30,
        -30,   0,  15,  20,  20,  15,   0, -30,
        -30,   5,  10,  15,  15,  10,   5, -30,
        -40, -20,   0,   5,   5,   0, -20, -40,
        -50, -40, -30, -30, -30, -30, -40, -50,
    };

    private static readonly int[] BishopTable =
    {
        -20, -10, -10, -10, -10, -10, -10, -20,
        -10,   0,   0,   0,   0,   0,   0, -10,
        -10,   0,   5,  10,  10,   5,   0, -10,
        -10,   5,   5,  10,  10,   5,   5, -10,
        -10,   0,  10,  10,  10,  10,   0, -10,
        -10,  10,  10,  10,  10,  10,  10, -10,
        -10,   5,   0,   0,   0,   0,   5, -10,
        -20, -10, -10, -10, -10, -10, -10, -20,
    };

    private static readonly int[] RookTable =
    {
          0,   0,   0,   0,   0,   0,   0,   0,
          5,  10,  10,  10,  10,  10,  10,   5,
         -5,   0,   0,   0,   0,   0,   0,  -5,
         -5,   0,   0,   0,   0,   0,   0,  -5,
         -5,   0,   0,   0,   0,   0,   0,  -5,
         -5,   0,   0,   0,   0,   0,   0,  -5,
         -5,   0,   0,   0,   0,   0,   0,  -5,
          0,   0,   0,   5,   5,   0,   0,   0,
    };

    private static readonly int[] QueenTable =
    {
        -20, -10, -10,  -5,  -5, -10, -10, -20,
        -10,   0,   0,   0,   0,   0,   0, -10,
        -10,   0,   5,   5,   5,   5,   0, -10,
         -5,   0,   5,   5,   5,   5,   0,  -5,
          0,   0,   5,   5,   5,   5,   0,  -5,
        -10,   5,   5,   5,   5,   5,   0, -10,
        -10,   0,   5,   0,   0,   0,   0, -10,
        -20, -10, -10,  -5,  -5, -10, -10, -20,
    };

    // Middlegame: stay behind the pawns, away from the centre.
    private static readonly int[] KingMiddleTable =
    {
        -30, -40, -40, -50, -50, -40, -40, -30,
        -30, -40, -40, -50, -50, -40, -40, -30,
        -30, -40, -40, -50, -50, -40, -40, -30,
        -30, -40, -40, -50, -50, -40, -40, -30,
        -20, -30, -30, -40, -40, -30, -30, -20,
        -10, -20, -20, -20, -20, -20, -20, -10,
         20,  20,   0,   0,   0,   0,  20,  20,
         20,  30,  10,   0,   0,  10,  30,  20,
    };

    // Endgame: few pieces left, so the king is safe and should be active.
    private static readonly int[] KingEndTable =
    {
        -50, -40, -30, -20, -20, -30, -40, -50,
        -30, -20, -10,   0,   0, -10, -20, -30,
        -30, -10,  20,  30,  30,  20, -10, -30,
        -30, -10,  30,  40,  40,  30, -10, -30,
        -30, -10,  30,  40,  40,  30, -10, -30,
        -30, -10,  20,  30,  30,  20, -10, -30,
        -30, -30,   0,   0,   0,   0, -30, -30,
        -50, -30, -30, -30, -30, -30, -30, -50,
    };

    // Game phase: 24 with all pieces on the board, 0 with only kings and pawns.
    private const int MaxPhase = 24;

    // Position of `square` in a table, for a piece of the given colour.
    // White: rank 8 is table row 0. Black: mirrored, so rank 1 is row 0.
    private static int TableIndex(int square, bool white)
    {
        int file = square % 8, rank = square / 8;
        int row = white ? 7 - rank : rank;
        return row * 8 + file;
    }

    // Score from the side to move's point of view, in centipawns.
    public int Evaluate()
    {
        int score = 0;   // White minus Black
        int phase = 0;

        for (int square = 0; square < 64; square++)
        {
            char piece = squares[square];
            if (piece == '.') continue;

            bool white = char.IsUpper(piece);
            int index = TableIndex(square, white);

            int value = char.ToUpper(piece) switch
            {
                'P' => 100 + PawnTable[index],
                'N' => 320 + KnightTable[index],
                'B' => 330 + BishopTable[index],
                'R' => 500 + RookTable[index],
                'Q' => 900 + QueenTable[index],
                _   => 0,                       // king: below
            };
            phase += char.ToUpper(piece) switch { 'N' or 'B' => 1, 'R' => 2, 'Q' => 4, _ => 0 };

            score += white ? value : -value;
        }

        // "Tapered" king: blend the two king tables by how many pieces are left.
        phase = Math.Min(phase, MaxPhase);
        score += KingScore(whiteKing, white: true, phase) - KingScore(blackKing, white: false, phase);

        return WhiteToMove ? score : -score;
    }

    private static int KingScore(int square, bool white, int phase)
    {
        int index = TableIndex(square, white);
        return (KingMiddleTable[index] * phase + KingEndTable[index] * (MaxPhase - phase)) / MaxPhase;
    }

    // Plain material value, also used for move ordering.
    private static int PieceValue(char piece) => char.ToUpper(piece) switch
    {
        'P' => 100,
        'N' => 320,
        'B' => 330,
        'R' => 500,
        'Q' => 900,
        _   => 0      // king or empty
    };
}
