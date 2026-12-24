using System.Globalization;

// Turns an engine score (White's point of view, centipawns) into text:
//   +0.35        White is better by about a third of a pawn
//   -1.00        Black is a pawn up
//   +mate in 2   White mates in 2 moves
//   -mate in 1   Black mates in 1 move
public static class ScoreText
{
    // Real material scores are far below this; mate scores are close to MateScore.
    private const int MateThreshold = Board.MateScore - 1000;

    public static bool IsMate(int score) => Math.Abs(score) >= MateThreshold;

    // Number of the winner's moves until mate.
    // A mate score is MateScore - ply, where ply is the number of half-moves
    // from the root to the checkmate. The winner plays every other half-move,
    // so the mate takes (ply + 1) / 2 of the winner's moves.
    public static int MateIn(int score)
    {
        int ply = Board.MateScore - Math.Abs(score);
        return (ply + 1) / 2;
    }

    public static string Format(int score)
    {
        if (IsMate(score))
            return $"{(score > 0 ? "+" : "-")}mate in {MateIn(score)}";

        // InvariantCulture: always "0.35", never "0,35", whatever the PC's language.
        return (score / 100.0).ToString("+0.00;-0.00;+0.00", CultureInfo.InvariantCulture);
    }
}
