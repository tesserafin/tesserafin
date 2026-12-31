#pragma warning disable CS1591

using System;
using System.IO;
using System.Linq;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.Resolvers;
using Tesserafin.Data.Enums;
using Tesserafin.Naming.Book;

namespace Tesserafin.Server.Core.Library.Resolvers.Books
{
    public class BookResolver : ItemResolver<Book>
    {
        private readonly string[] _validExtensions = { ".azw", ".azw3", ".cb7", ".cbr", ".cbt", ".cbz", ".epub", ".fb2", ".fb2.zip", ".fbz", ".mobi", ".pdf" };

        protected override Book? Resolve(ItemResolveArgs args)
        {
            var collectionType = args.GetCollectionType();

            // Only process items that are in a collection folder containing books
            if (collectionType != CollectionType.books)
            {
                return null;
            }

            if (args.IsDirectory)
            {
                return GetBook(args);
            }

            if (GetExtension(args.Path) is not { } extension)
            {
                return null;
            }

            var result = BookFileNameParser.Parse(Path.GetFileName(args.Path)[..^extension.Length]);

            return new Book
            {
                Path = args.Path,
                Name = result.Name ?? string.Empty,
                IndexNumber = result.Index,
                ParentIndexNumber = result.ParentIndex,
                ProductionYear = result.Year,
                // The folder of a library is no series: its books would all be of the series "books".
                SeriesName = result.SeriesName
                    ?? (args.Parent?.IsTopParent == true ? string.Empty : Path.GetFileName(Path.GetDirectoryName(args.Path))),
                IsInMixedFolder = true,
            };
        }

        private string? GetExtension(string path)
            => Array.Find(_validExtensions, extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

        private Book? GetBook(ItemResolveArgs args)
        {
            var bookFiles = args.FileSystemChildren.Where(f => GetExtension(f.FullName) is not null).ToList();

            // directory is only considered a book when it contains exactly one supported file
            // other library structures with multiple books to a directory will get picked up as individual files
            if (bookFiles.Count != 1)
            {
                return null;
            }

            var result = BookFileNameParser.Parse(Path.GetFileName(args.Path));

            return new Book
            {
                Path = bookFiles[0].FullName,
                Name = result.Name ?? string.Empty,
                IndexNumber = result.Index,
                ParentIndexNumber = result.ParentIndex,
                ProductionYear = result.Year,
                SeriesName = result.SeriesName ?? string.Empty,
            };
        }
    }
}
