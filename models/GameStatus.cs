public enum GameStatus
{
    InProgress,
    Checkmate,       // the side to move is in check and has no legal move
    Stalemate,       // the side to move is NOT in check and has no legal move: draw
    RepetitionDraw,  // the same position for the third time: draw
    FiftyMoveDraw,   // 50 moves each without a capture or pawn move: draw
}
