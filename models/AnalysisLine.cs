// One line of analysis: a root move, its exact score and the expected continuation.
// Score is from White's point of view, in centipawns (100 = one pawn).
// Moves[0] is the root move itself.
public record AnalysisLine(int Score, IReadOnlyList<string> Moves);
