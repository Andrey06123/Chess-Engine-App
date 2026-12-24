// Search and analysis.
public partial class Board
{
    // Mate scores are counted from the root: being mated "now" (at the root)
    // is -MateScore, being mated after `ply` half-moves is -MateScore + ply.
    // So a faster mate is a bigger number for the winner, and the score alone
    // tells us how far away the mate is (needed for "mate in N").
    public const int MateScore = 100000;
    private const int Infinity = 1000000;

    // Deepest ply the search can reach (buffers are allocated for this many).
    private const int MaxPly = 128;

    private static readonly int[] NoLine = [];

    // One move buffer per ply: a node at ply 5 writes its moves into
    // moveBuffers[5], and its children use moveBuffers[6], so nothing is
    // overwritten and nothing is allocated while searching.
    private int[][]? moveBuffers;
    private readonly int[] orderKeys = new int[256];

    private CancellationToken cancelToken;

    // How many positions the last search visited (for speed measurements).
    public long NodesSearched { get; private set; }

    private void PrepareSearch(CancellationToken token)
    {
        cancelToken = token;
        NodesSearched = 0;
        if (moveBuffers == null)
        {
            moveBuffers = new int[MaxPly + 1][];
            for (int i = 0; i < moveBuffers.Length; i++) moveBuffers[i] = new int[256];
        }
    }

    // ---------------- move ordering ----------------

    // Captures first, the most valuable victim first; between equal victims,
    // the cheapest attacker first ("MVV-LVA").
    private int MoveOrderKey(int move) =>
        PieceValue(squares[To(move)]) * 1024 - PieceValue(squares[From(move)]);

    // Sorts the first `count` moves, biggest key first. Insertion sort is
    // simple and fast for ~40 moves, and stable: equal keys keep their order.
    private void OrderMoves(int[] moves, int count)
    {
        for (int i = 0; i < count; i++)
            orderKeys[i] = MoveOrderKey(moves[i]);

        for (int i = 1; i < count; i++)
        {
            int move = moves[i], key = orderKeys[i], j = i - 1;
            while (j >= 0 && orderKeys[j] < key)
            {
                moves[j + 1] = moves[j];
                orderKeys[j + 1] = orderKeys[j];
                j--;
            }
            moves[j + 1] = move;
            orderKeys[j + 1] = key;
        }
    }

    // ---------------- negamax with alpha-beta ----------------

    // Score of a position with no legal moves: mated, or stalemate (draw).
    private int NoMovesScore(int ply) => InCheck() ? -MateScore + ply : 0;

    // Returns the score from the side to move's point of view together with
    // the principal variation (PV): the line both sides are expected to play.
    // ply = how many half-moves we are away from the root position.
    private (int Score, int[] Line) Search(int depth, int ply, int alpha, int beta)
    {
        // Stop quickly when the caller cancels. The exception unwinds the
        // whole search; the finally blocks still undo every move.
        cancelToken.ThrowIfCancellationRequested();
        NodesSearched++;

        int[] moves = moveBuffers![ply];

        if (depth == 0)
            return (HasLegalMove(moves) ? Evaluate() : NoMovesScore(ply), NoLine);

        int count = GeneratePseudoMoves(moves);
        OrderMoves(moves, count);

        int[] bestLine = NoLine;
        int legalMoves = 0;

        for (int i = 0; i < count; i++)
        {
            int move = moves[i];
            char captured = Play(move);
            try
            {
                if (MoverInCheck()) continue;         // illegal; `finally` still undoes it
                legalMoves++;

                var (childScore, childLine) = Search(depth - 1, ply + 1, -beta, -alpha);
                int score = -childScore;

                if (score >= beta)                    // cut: opponent avoids this line
                    return (beta, NoLine);

                if (score > alpha)                    // new best move: keep its line
                {
                    alpha = score;
                    bestLine = [move, .. childLine];
                }
            }
            finally
            {
                Undo(move, captured);
            }
        }

        if (legalMoves == 0)                          // checkmate or stalemate
            return (NoMovesScore(ply), NoLine);

        return (alpha, bestLine);
    }

    // Best score (side to move's point of view) and the principal variation.
    public (int Score, List<string> Line) FindBestLine(int depth, CancellationToken token = default)
    {
        PrepareSearch(token);
        var (score, line) = Search(depth, 0, -Infinity, Infinity);
        return (score, MoveNames(line));
    }

    public string FindBestMove(int depth) =>
        FindBestLine(depth).Line.FirstOrDefault() ?? "";

    // ---------------- top N analysis ----------------

    // The `count` best root moves, each with an EXACT score and its full line.
    //
    // Why one alpha-beta search is not enough: after the best move is found,
    // alpha-beta only proves "this other move is no better than alpha" and
    // stops. Those moves get an upper bound, not a score, and no line.
    //
    // Solution ("multi-PV"): search every root move separately with the window
    // (alpha = score of the current N-th best move, beta = +infinity).
    //  - beta is +infinity, so a root move can never fail high: a result above
    //    alpha is always the exact score.
    //  - a result <= alpha means "not better than our N-th best": it is only
    //    a bound, but we don't need its exact value, it is not in the top N.
    // Until we have N moves, alpha is -infinity, so the first N moves always
    // get exact scores. Each move that enters the top N pushes out the worst.
    //
    // Iterative deepening: we search depth 1, 2, ... up to `depth`. After each
    // depth the root moves are re-sorted by score, so the next, deeper search
    // tries the best ones first (good moves first = a higher alpha sooner =
    // more cutoffs). `onDepthDone` reports each finished depth, so a UI can
    // show results while the deeper search is still running.
    //
    // Scores in the result are from WHITE's point of view, in centipawns.
    // With fewer than `count` legal moves the list is shorter; it is empty
    // in checkmate or stalemate.
    // Cancelling the token throws OperationCanceledException.
    public List<AnalysisLine> AnalyzeTopMoves(int depth, int count = 3,
        CancellationToken token = default,
        Action<int, List<AnalysisLine>>? onDepthDone = null)
    {
        PrepareSearch(token);

        int[] ordered = LegalMoves().ToArray();
        OrderMoves(ordered, ordered.Length);
        List<int> rootMoves = ordered.ToList();

        var result = new List<AnalysisLine>();

        for (int d = 1; d <= depth; d++)
        {
            var top = new List<(int Score, int[] Line)>();   // best first
            var scores = new Dictionary<int, int>();         // for re-sorting

            foreach (int move in rootMoves)
            {
                int alpha = top.Count < count ? -Infinity : top[^1].Score;

                char captured = Play(move);
                int childScore;
                int[] childLine;
                try
                {
                    (childScore, childLine) = Search(d - 1, 1, -Infinity, -alpha);
                }
                finally
                {
                    Undo(move, captured);
                }

                int score = -childScore;
                scores[move] = score;

                if (score > alpha)                   // exact score: enters the top N
                {
                    int index = top.FindIndex(t => t.Score < score);
                    if (index < 0) index = top.Count;
                    top.Insert(index, (score, [move, .. childLine]));
                    if (top.Count > count) top.RemoveAt(count);
                }
            }

            rootMoves = rootMoves.OrderByDescending(m => scores[m]).ToList();

            result = top.Select(t => new AnalysisLine(WhiteToMove ? t.Score : -t.Score, MoveNames(t.Line)))
                        .ToList();
            onDepthDone?.Invoke(d, result);
        }
        return result;
    }
}
