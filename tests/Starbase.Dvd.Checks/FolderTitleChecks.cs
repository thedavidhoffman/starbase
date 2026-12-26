using Starbase.Dvd;

internal static class FolderTitleChecks
{
    internal static void Run(Action<bool, string> check)
    {
        string folder = Directory.CreateTempSubdirectory("dvd-title-checks-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "VIDEO_TS.IFO"), []);
            string Part(int index) => Path.Combine(folder, $"VTS_01_{index}.VOB");
            File.WriteAllBytes(Part(1), new byte[2048]);
            File.WriteAllBytes(Part(3), new byte[4096]);
            var video = new VideoInfo("NTSC", "4:3", 720, 480);
            var cell = new Cell(1, 1, 0, 3, 1, 1, 0, 0, 0, 0);
            var set = new TitleSet(1, video, video, [], [], [new Pgc { Cells = [cell] }], []);
            void Validate() => DvdSourceSnapshot.Capture(folder, true).ValidateTitles([set]);
            void Reject(string reason)
            {
                try { Validate(); }
                catch (InvalidDataException e) { check(e.Message.Contains(reason), "Folder validation reports " + reason); return; }
                throw new Exception("Accepted incomplete title: " + reason);
            }
            Reject("VTS_01_2.VOB");
            File.WriteAllBytes(Part(2), new byte[2048]);
            Validate();
            File.WriteAllBytes(Part(3), new byte[2048]);
            Reject("requires 4 sectors");
            File.WriteAllBytes(Part(3), new byte[2047]);
            Reject("incomplete VTS_01_3.VOB");
            File.WriteAllBytes(Part(3), new byte[4096]);
            Validate();
            check(true, "Restored split title covers the inclusive last cell sector");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
