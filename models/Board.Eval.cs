// Evaluation: how good is the position, without searching?
public partial class Board
{
    // Score from the side to move's point of view, in centipawns.
    public int Evaluate()
    {
        int score = 0;

        foreach (char piece in squares)
        {
            int value = PieceValue(piece);
            score += char.IsUpper(piece) ? value : -value;
        }
        return WhiteToMove ? score : -score;
    }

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
