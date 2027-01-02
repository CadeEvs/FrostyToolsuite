using FrostySdk.IO;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace FrostyModManager.Compression
{
    public class ZipDecompressor : IDecompressor
    {
        private ZipArchive archive;
        private ZipArchiveEntry currentEntry;

        public bool OpenArchive(string filename)
        {
            archive = new ZipArchive(new FileStream(filename, FileMode.Open, FileAccess.Read), ZipArchiveMode.Read);

            int oemCodePage = CultureInfo.CurrentCulture.TextInfo.OEMCodePage;
            if (oemCodePage != Encoding.UTF8.CodePage)
            {
                bool hasInvalidUtf8 = false;
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (entry.FullName.IndexOf('\uFFFD') != -1)
                    {
                        hasInvalidUtf8 = true;
                        break;
                    }
                }
                if (hasInvalidUtf8)
                {
                    archive.Dispose();
                    archive = new ZipArchive(
                        new FileStream(filename, FileMode.Open, FileAccess.Read),
                        ZipArchiveMode.Read,
                        false,
                        Encoding.GetEncoding(oemCodePage));
                }
            }

            return true;
        }

        public void CloseArchive()
        {
            archive?.Dispose();
            archive = null;
            currentEntry = null;
        }

        public IEnumerable<CompressedFileInfo> EnumerateFiles()
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                currentEntry = entry;
                yield return new CompressedFileInfo(entry.FullName, (ulong)entry.CompressedLength, (ulong)entry.Length, entry.Open());
            }
            currentEntry = null;
        }

        public void DecompressToFile(string filename)
        {
            using (Stream stream = currentEntry.Open())
            using (FileStream fs = new FileStream(filename, FileMode.Create))
                stream.CopyTo(fs);
        }

        public byte[] DecompressToMemory()
        {
            using (Stream stream = currentEntry.Open())
            using (MemoryStream ms = new MemoryStream())
            {
                stream.CopyTo(ms);
                return ms.ToArray();
            }
        }
    }

    public class ZipCompressor
    {
        ZipArchive archive;
        string name;

        public bool CreateArchive(string filename)
        {
            archive = ZipFile.Open(filename, ZipArchiveMode.Create);
            name = filename;
            return true;
        }

        public void AddEntry(string fileName)
        {
            archive.CreateEntryFromFile(name, fileName);
        }
    }
}
