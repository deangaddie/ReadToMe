using System.Diagnostics;
using Read2Me.Services;

// `parent`: starts this program again as `child` through the host's shared start info
// (ChildProcess.StartInfo), prints the child's process id and waits to be killed. It starts the
// child from a thread that then exits, as the host's thread-pool threads do: on Linux the death
// signal follows the thread that forked, so the child must outlive that thread.
// `child`: waits forever. It never writes, so a closed pipe can't end it: only the OS can.
switch (args.FirstOrDefault())
{
    case "parent":
        var self = Environment.ProcessPath!;
        // Run as `dotnet Read2Me.ChildProcessParent.dll` the process path is dotnet, which needs the dll.
        string[] childArgs = Path.GetFileNameWithoutExtension(self) == "dotnet"
            ? [System.Reflection.Assembly.GetEntryAssembly()!.Location, "child"]
            : ["child"];
        var starter = new Thread(() =>
        {
            using var child = Process.Start(ChildProcess.StartInfo(self, childArgs))!;
            Console.WriteLine(child.Id);
            Console.Out.Flush();
        });
        starter.Start();
        starter.Join();
        Thread.Sleep(Timeout.Infinite);
        return 0;
    case "child":
        Thread.Sleep(Timeout.Infinite);
        return 0;
    default:
        Console.Error.WriteLine("usage: Read2Me.ChildProcessParent parent|child");
        return 2;
}
