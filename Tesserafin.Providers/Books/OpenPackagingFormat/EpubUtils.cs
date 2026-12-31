using System;
using System.Collections.Generic;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace Tesserafin.Providers.Books.OpenPackagingFormat
{
    /// <summary>
    /// Utilities for EPUB files.
    /// </summary>
    public static class EpubUtils
    {
        /// <summary>
        /// Attempt to read content from ZIP archive.
        /// </summary>
        /// <param name="epub">The ZIP archive.</param>
        /// <returns>The content file path.</returns>
        public static string? ReadContentFilePath(ZipArchive epub)
        {
            var container = epub.GetEntry("META-INF/container.xml");
            if (container == null)
            {
                return null;
            }

            using var containerStream = container.Open();

            XNamespace containerNamespace = "urn:oasis:names:tc:opendocument:xmlns:container";
            var containerDocument = XDocument.Load(containerStream);
            var element = containerDocument.Descendants(containerNamespace + "rootfile").FirstOrDefault();

            return element?.Attribute("full-path")?.Value;
        }

        /// <summary>
        /// Finds what a file of the archive refers to.
        /// </summary>
        /// <param name="from">The path of the file that has the reference.</param>
        /// <param name="reference">The reference, as an address relative to that file.</param>
        /// <returns>The path in the archive.</returns>
        public static string ResolvePath(string from, string reference)
        {
            var path = new List<string>(reference.StartsWith('/') ? [] : from.Split('/')[..^1]);
            foreach (var part in Uri.UnescapeDataString(reference.Split('#')[0]).Split('/'))
            {
                if (part == ".." && path.Count > 0)
                {
                    path.RemoveAt(path.Count - 1);
                }
                else if (part.Length > 0 && part is not "." and not "..")
                {
                    path.Add(part);
                }
            }

            return string.Join('/', path);
        }
    }
}
