var board = new Board();

while (true)
{
    board.Print();

    if (board.GenerateMoves().Count == 0)
    {
        Console.WriteLine(board.InCheck() ? "Checkmate!" : "Stalemate!");
        break;
    }

    if (!board.WhiteToMove)
    {
        var (score, line) = board.FindBestLine(4);
        Console.WriteLine($"Engine plays {line[0]}  (score {score / 100.0:+0.00;-0.00;0.00} for Black, " +
                          $"expected line: {string.Join(" ", line)})");
        board.MakeMove(line[0]);
        continue;
    }

    var top = board.AnalyzeTopMoves(3);       // depth 3 keeps the console quick
    for (int i = 0; i < top.Count; i++)
        Console.WriteLine($"{i + 1}. {ScoreText.Format(top[i].Score)}  {string.Join(" ", top[i].Moves)}");

    Console.Write("Your move: ");
    string? input = Console.ReadLine();
    if (input is null || input == "quit") break;

    if (input == "undo")                      // take back the engine's reply and your move
    {
        board.UndoMove();
        board.UndoMove();
        continue;
    }

    if (!board.MakeMove(input))
        Console.WriteLine("Illegal move");
}