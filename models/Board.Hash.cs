// Zobrist hashing: a 64-bit "fingerprint" of the position.
//
// Every (piece, square) pair gets a fixed random number, and so do
// "Black to move" and each combination of castling rights. The hash of a
// position is the XOR of the numbers of everything that is true in it.
// XOR undoes itself (x ^ k ^ k == x), so a move only needs a few XORs
// instead of recomputing from scratch. Undo simply restores the old hash.
// Two different positions get the same hash only with tiny probability.
public partial class Board
{
    private static readonly ulong[,] PieceSquareKeys = new ulong[12, 64];
    private static readonly ulong BlackToMoveKey;
    private static readonly ulong[] CastlingKeys = new ulong[16];   // one per rights combination
    private static readonly ulong[] EnPassantKeys = new ulong[8];   // one per file

    // 'P','N','B','R','Q','K' -> 0..5, black pieces -> 6..11 (a lookup by char code).
    private static readonly int[] PieceIndex = new int[128];

    static Board()
    {
        const string pieces = "PNBRQKpnbrqk";
        for (int i = 0; i < pieces.Length; i++) PieceIndex[pieces[i]] = i;

        var random = new Random(20261224);   // fixed seed: same keys every run
        for (int piece = 0; piece < 12; piece++)
            for (int square = 0; square < 64; square++)
                PieceSquareKeys[piece, square] = (ulong)random.NextInt64();
        BlackToMoveKey = (ulong)random.NextInt64();
        for (int i = 0; i < CastlingKeys.Length; i++)
            CastlingKeys[i] = (ulong)random.NextInt64();
        for (int i = 0; i < EnPassantKeys.Length; i++)
            EnPassantKeys[i] = (ulong)random.NextInt64();
    }

    private static ulong Key(char piece, int square) => PieceSquareKeys[PieceIndex[piece], square];

    // The hash of the current position, kept up to date by Play.
    private ulong hash;

    // Full computation, only needed once (in the constructor).
    private ulong ComputeHash()
    {
        ulong h = 0;
        for (int square = 0; square < 64; square++)
            if (squares[square] != '.') h ^= Key(squares[square], square);
        if (!WhiteToMove) h ^= BlackToMoveKey;
        h ^= CastlingKeys[castlingRights];
        if (enPassantSquare != NoSquare) h ^= EnPassantKeys[enPassantSquare % 8];
        return h;
    }

    // A piece leaves `from`, `placed` arrives on `to` (a different piece only for
    // promotions), maybe a piece is captured on capturedSquare (only
    // different from `to` for en passant), and the side to move changes.
    private void UpdateHash(char piece, char placed, int from, int to, char captured, int capturedSquare)
    {
        hash ^= Key(piece, from) ^ Key(placed, to) ^ BlackToMoveKey;
        if (captured != '.') hash ^= Key(captured, capturedSquare);
    }
}
