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
        pathHashes[0] = hash;                         // the root of the search
        if (moveBuffers == null)
        {
            moveBuffers = new int[MaxPly + 1][];
            for (int i = 0; i < moveBuffers.Length; i++) moveBuffers[i] = new int[256];
        }
        hashMoveKeys ??= new ulong[HashTableSize];
        hashMoves ??= new int[HashTableSize];
        Array.Clear(killers);
        Array.Clear(historyScores);
    }

    // ---------------- move ordering ----------------
    //
    // Alpha-beta is fastest when the best move is searched first: then every
    // other move is refuted quickly. Order used here:
    //   1. the hash move: the best move found earlier in this same position
    //   2. captures and promotions, most valuable victim first (MVV-LVA)
    //   3. killer moves: quiet moves that caused a cutoff at this ply before
    //   4. other quiet moves, by history score
    // Ordering only changes the SPEED. The scores stay exactly the same.

    // Hash move table: position hash -> best move found there.
    // With iterative deepening, the depth-5 search finds the depth-4 best move
    // here and tries it first, in every position of the tree, not only the root.
    // (A full "transposition table" also stores scores and reuses them. We keep
    // it to moves only: simpler, and analysis lines are never cut short.)
    private const int HashTableBits = 18;
    private const int HashTableSize = 1 << HashTableBits;    // 262,144 entries
    private ulong[]? hashMoveKeys;
    private int[]? hashMoves;

    private int ProbeHashMove()
    {
        int index = (int)(hash & (HashTableSize - 1));
        return hashMoveKeys![index] == hash ? hashMoves![index] : NoMove;
    }

    private void StoreHashMove(ulong positionKey, int move)
    {
        int index = (int)(positionKey & (HashTableSize - 1));
        hashMoveKeys![index] = positionKey;
        hashMoves![index] = move;
    }

    // "a1a1" can never be a real move, so 0 means "no move".
    private const int NoMove = 0;

    // Killer moves: two quiet moves per ply that recently caused a cutoff.
    // A move that refutes one line often refutes its sibling lines too.
    private readonly int[,] killers = new int[MaxPly + 1, 2];

    // History: how often each quiet move (from, to) caused a cutoff anywhere,
    // weighted by depth. A move is an int below 4096, so it is the index.
    private readonly int[] historyScores = new int[64 * 64];
    private const int HistoryLimit = 500_000;                // stays below killer keys

    private void RecordQuietCutoff(int move, int ply, int depth)
    {
        if (killers[ply, 0] != move)
        {
            killers[ply, 1] = killers[ply, 0];
            killers[ply, 0] = move;
        }

        historyScores[move] += depth * depth;
        if (historyScores[move] > HistoryLimit)              // keep numbers small
            for (int i = 0; i < historyScores.Length; i++) historyScores[i] /= 2;
    }

    private int MoveOrderKey(int move, int ply, int hashMove)
    {
        if (move == hashMove) return 10_000_000;

        char victim = squares[To(move)];
        if (IsEnPassant(squares[From(move)], From(move), To(move), enPassantSquare))
            victim = 'p';                             // en passant captures a pawn
        // Captures and promotions first: biggest gain (victim + new piece) first.
        int gain = PieceValue(victim) + PieceValue(PromotionLetters[Promotion(move)]);
        if (gain > 0)
            return 1_000_000 + gain * 1024 - PieceValue(squares[From(move)]);

        if (move == killers[ply, 0]) return 900_000;
        if (move == killers[ply, 1]) return 800_000;
        return historyScores[move];
    }

    // Sorts the first `count` moves, biggest key first. Insertion sort is
    // simple and fast for ~40 moves, and stable: equal keys keep their order.
    private void OrderMoves(int[] moves, int count, int ply, int hashMove)
    {
        for (int i = 0; i < count; i++)
            orderKeys[i] = MoveOrderKey(moves[i], ply, hashMove);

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

    // ---------------- search options ----------------
    // Switches for the pruning techniques that skip lines which PROBABLY don't
    // matter (unlike alpha-beta, which only skips lines that CAN'T matter).
    // On by default; they exist so the effect of each one can be measured.
    public bool UseNullMovePruning { get; set; } = true;
    public bool UseLateMoveReductions { get; set; } = true;

    // Scores this close to MateScore mean "mate found", not material.
    private const int MateThreshold = MateScore - 1000;

    // Returns the score from the side to move's point of view together with
    // the principal variation (PV): the line both sides are expected to play.
    // ply = how many half-moves we are away from the root position.
    // allowNull = false right after a null move (never pass twice in a row).
    private (int Score, int[] Line) Search(int depth, int ply, int alpha, int beta, bool allowNull = true)
    {
        // Stop quickly when the caller cancels. The exception unwinds the
        // whole search; the finally blocks still undo every move.
        cancelToken.ThrowIfCancellationRequested();
        NodesSearched++;

        if (ply >= MaxPly) return (Evaluate(), NoLine);   // safety net, never reached in practice

        // Draws: 50-move rule, or a position that already happened (in the
        // game or earlier in this line). If repeating once is good for one
        // side, it can repeat again, so a repeated position is scored as a
        // draw right away. Not at the root: there we must pick a move.
        pathHashes[ply] = hash;
        if (ply > 0 && (halfmoveClock >= 100 || IsRepetition(ply)))
            return (0, NoLine);

        // Check extension: when in check, search one ply deeper. There are
        // only a few replies to a check, so this is cheap, and it means a
        // check at the last ply is always answered (so mates are not missed).
        bool inCheck = InCheck();
        if (inCheck) depth++;

        // Depth used up: don't just evaluate, settle the captures first.
        if (depth <= 0)
            return (Quiesce(ply, alpha, beta), NoLine);

        // ----- null-move pruning -----
        // "Let the opponent move twice in a row. If I am STILL >= beta, my
        // position is so good that the opponent will never allow it: stop."
        // Passing is almost always worse than the best real move, so this is
        // a safe bet, and the null-move search is shallow (depth - 1 - R)
        // with a zero-width window (beta-1, beta), so it costs very little.
        // When not to do it:
        //  - in check: passing would be illegal (the king could be captured)
        //  - only king and pawns left: there "zugzwang" is common, where
        //    every move makes things worse and passing would be best, so the
        //    "passing is worse" bet is wrong
        //  - beta is a mate score or infinite: the cutoff would be meaningless
        //  - right after another null move
        if (UseNullMovePruning && allowNull && !inCheck && depth >= 3
            && Math.Abs(beta) < MateThreshold && HasPieces(WhiteToMove))
        {
            int reduction = depth >= 6 ? 3 : 2;           // "R": deeper searches can afford more
            var saved = PlayNullMove();
            int nullScore;
            try
            {
                nullScore = -Search(depth - 1 - reduction, ply + 1, -beta, -beta + 1, allowNull: false).Score;
            }
            finally
            {
                UndoNullMove(saved);
            }
            if (nullScore >= beta) return (beta, NoLine);
        }

        ulong positionKey = hash;                     // `hash` changes while we try moves

        int[] moves = moveBuffers![ply];
        int count = GeneratePseudoMoves(moves);
        OrderMoves(moves, count, ply, ProbeHashMove());

        int[] bestLine = NoLine;
        int bestMove = NoMove;
        int legalMoves = 0;

        for (int i = 0; i < count; i++)
        {
            int move = moves[i];
            var undo = Play(move);
            try
            {
                if (MoverInCheck()) continue;         // illegal; `finally` still undoes it
                legalMoves++;

                int score;
                int[] childLine = NoLine;

                if (CanReduce(move, undo, legalMoves, depth, ply, inCheck))
                {
                    // ----- late move reduction -----
                    // A late quiet move: first a cheap test with less depth and a
                    // zero-width window: "can this move beat alpha at all?"
                    int reduction = legalMoves > 6 && depth >= 5 ? 2 : 1;
                    score = -Search(depth - 1 - reduction, ply + 1, -alpha - 1, -alpha).Score;

                    // Surprise, it might be good: search it properly after all.
                    if (score > alpha)
                    {
                        (int childScore, childLine) = Search(depth - 1, ply + 1, -beta, -alpha);
                        score = -childScore;
                    }
                }
                else
                {
                    (int childScore, childLine) = Search(depth - 1, ply + 1, -beta, -alpha);
                    score = -childScore;
                }

                if (score >= beta)                    // cut: opponent avoids this line
                {
                    StoreHashMove(positionKey, move);
                    if (undo.Captured == '.' && Promotion(move) == 0)   // quiet moves only
                        RecordQuietCutoff(move, ply, depth);
                    return (beta, NoLine);
                }

                if (score > alpha)                    // new best move: keep its line
                {
                    alpha = score;
                    bestMove = move;
                    bestLine = [move, .. childLine];
                }
            }
            finally
            {
                Undo(move, undo);
            }
        }

        if (legalMoves == 0)                          // checkmate or stalemate
            return (NoMovesScore(ply), NoLine);

        if (bestMove != NoMove) StoreHashMove(positionKey, bestMove);
        return (alpha, bestLine);
    }

    // ---------------- repetitions ----------------

    // pathHashes[p] = hash of the position at ply p of the line being searched.
    private readonly ulong[] pathHashes = new ulong[MaxPly + 2];

    // Did the current position (at `ply`) occur before?
    // Only every 2nd position can be equal (same side to move), and only
    // since the last capture or pawn move (halfmoveClock), so few are checked.
    // Positions before the root are in gameHashes: ply -1 is the last one.
    private bool IsRepetition(int ply)
    {
        for (int back = 2; back <= halfmoveClock; back += 2)
        {
            int earlier = ply - back;
            if (earlier >= 0)
            {
                if (pathHashes[earlier] == hash) return true;
            }
            else
            {
                int index = gameHashes.Count + earlier;
                if (index < 0) break;
                if (gameHashes[index] == hash) return true;
            }
        }
        return false;
    }

    // ---------------- late move reductions ----------------
    //
    // Moves are ordered best-first, so the best move is usually among the
    // first few. Moves late in the list are rarely good: search them with
    // less depth, and only search again at full depth if one surprises us.
    // Only "boring" moves are reduced. Never:
    //  - the first 3 moves (hash move, best captures, ...)
    //  - captures and promotions: they change material
    //  - killer moves: they refuted a sibling line, so they may be strong
    //  - moves when in check, or moves that give check: forcing lines matter
    //  - near the leaves (depth < 3): too little depth left to take away
    // Called after Play(move), so InCheck() means "this move gives check".
    private bool CanReduce(int move, UndoInfo undo, int moveNumber, int depth, int ply, bool inCheck) =>
        UseLateMoveReductions
        && moveNumber > 3
        && depth >= 3
        && !inCheck
        && undo.Captured == '.' && Promotion(move) == 0
        && move != killers[ply, 0] && move != killers[ply, 1]
        && !InCheck();

    // ---------------- quiescence search ----------------
    //
    // The horizon effect: a plain search stops at depth 0 and evaluates. If
    // the last move was QxP, it counts a pawn won, even if the queen is
    // captured right after. The engine then makes silly moves to push such
    // trouble just past its horizon.
    //
    // Quiescence search keeps playing CAPTURES (only captures, so it stays
    // small) until the position is quiet, and only then trusts Evaluate().
    //
    // "Stand pat": the side to move is never forced to capture. So the static
    // evaluation is a lower bound: if it already beats beta, we stop; and a
    // capture only counts if it does better than just standing still.
    private int Quiesce(int ply, int alpha, int beta)
    {
        cancelToken.ThrowIfCancellationRequested();
        NodesSearched++;

        int standPat = Evaluate();
        if (ply >= MaxPly) return standPat;

        if (standPat >= beta) return beta;
        if (standPat > alpha) alpha = standPat;

        int[] moves = moveBuffers![ply];
        int count = GeneratePseudoMoves(moves, capturesOnly: true);
        OrderMoves(moves, count, ply, NoMove);        // biggest victims first

        for (int i = 0; i < count; i++)
        {
            int move = moves[i];
            var undo = Play(move);
            try
            {
                if (MoverInCheck()) continue;

                int score = -Quiesce(ply + 1, -beta, -alpha);
                if (score >= beta) return beta;
                if (score > alpha) alpha = score;
            }
            finally
            {
                Undo(move, undo);
            }
        }
        return alpha;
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
        OrderMoves(ordered, ordered.Length, 0, NoMove);
        List<int> rootMoves = ordered.ToList();

        var result = new List<AnalysisLine>();

        for (int d = 1; d <= depth; d++)
        {
            var top = new List<(int Score, int[] Line)>();   // best first
            var scores = new Dictionary<int, int>();         // for re-sorting

            foreach (int move in rootMoves)
            {
                int alpha = top.Count < count ? -Infinity : top[^1].Score;

                var undo = Play(move);
                int childScore;
                int[] childLine;
                try
                {
                    (childScore, childLine) = Search(d - 1, 1, -Infinity, -alpha);
                }
                finally
                {
                    Undo(move, undo);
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
