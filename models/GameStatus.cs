public enum GameStatus
{
    InProgress,
    Checkmate,   // the side to move is in check and has no legal move
    Stalemate,   // the side to move is NOT in check and has no legal move: draw
}
