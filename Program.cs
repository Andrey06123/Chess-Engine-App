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
        string reply = board.FindBestMove(4);
        Console.WriteLine($"Engine plays {reply}");
        board.MakeMove(reply);
        continue;
    }

    Console.Write("Your move: ");
    string? input = Console.ReadLine();
    if (input is null || input == "quit") break;

    if (!board.MakeMove(input))
        Console.WriteLine("Illegal move");
}