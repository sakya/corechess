using Avalonia.Controls;
using ChessLib.Serialization;
using CoreChess.Utils;
using System.IO;

namespace CoreChess
{
    public class WindowSize
    {
        public WindowState State { get; set; }

        public double Width { get; set; }
        public double Height { get; set; }

        public int Y { get; set; }
        public int X { get; set; }

        public void Save(string path)
        {
            File.WriteAllText(path, Json.Serialize(this, CoreChessJsonContext.Default.WindowSize));
        } // Save

        public static WindowSize Load(string path)
        {
            return Json.Deserialize(File.ReadAllText(path), CoreChessJsonContext.Default.WindowSize);
        } // Load
    }
}
