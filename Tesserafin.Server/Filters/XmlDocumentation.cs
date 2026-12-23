using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Xml.XPath;

namespace Tesserafin.Server.Filters;

/// <summary>
/// The XML documentation files the OpenAPI document takes its descriptions from.
/// </summary>
internal static class XmlDocumentation
{
    /// <summary>
    /// Lists the documentation files of a directory, in <see cref="InOrder"/>.
    /// </summary>
    /// <param name="directory">The directory the server's documentation files are in.</param>
    /// <returns>The paths of the files.</returns>
    internal static IReadOnlyList<string> Files(string directory)
        => InOrder(Directory.EnumerateFiles(directory, "*.xml", SearchOption.TopDirectoryOnly));

    /// <summary>
    /// Sorts documentation files in ordinal order.
    /// </summary>
    /// <remarks>
    /// The order changes the document: when a property and the type it refers to both have a comment,
    /// Swashbuckle keeps the one from the last file it was given. A file system lists its files in an order of
    /// its own, so without a fixed one the same commit gives a different document on another machine.
    /// </remarks>
    /// <param name="files">The files, in any order.</param>
    /// <returns>The same files, sorted.</returns>
    internal static IReadOnlyList<string> InOrder(IEnumerable<string> files)
        => files.Order(StringComparer.Ordinal).ToArray();

    /// <summary>
    /// Reads a documentation file, with every reference to a type or a member replaced by its short name.
    /// </summary>
    /// <remarks>
    /// Swashbuckle copies a reference as the compiler wrote it, namespace included. An API client can do nothing
    /// with a namespace, and the contract would change whenever an internal type moves to another one.
    /// </remarks>
    /// <param name="file">The path of the file.</param>
    /// <returns>The documentation, ready for Swashbuckle.</returns>
    internal static XPathDocument Read(string file)
    {
        var documentation = XDocument.Load(file, LoadOptions.PreserveWhitespace);
        var references = documentation.Descendants()
            .Where(element => element.Name.LocalName is "see" or "seealso" && element.Attribute("cref") is not null)
            .ToArray();
        foreach (var reference in references)
        {
            if (reference.IsEmpty)
            {
                reference.ReplaceWith(new XElement("c", ShortName(reference.Attribute("cref")!.Value)));
            }
            else
            {
                reference.ReplaceWith(reference.Nodes());
            }
        }

        using var reader = documentation.CreateReader();
        return new XPathDocument(reader);
    }

    /// <summary>
    /// Turns <c>T:Namespace.Type</c> into <c>Type</c> and <c>P:Namespace.Type.Property</c> into <c>Type.Property</c>.
    /// </summary>
    private static string ShortName(string reference)
    {
        var name = reference[(reference.IndexOf(':', StringComparison.Ordinal) + 1)..].Split('(')[0];
        var parts = name.Split('.');
        return reference[0] is 'T' or 'N' ? parts[^1] : string.Join('.', parts.TakeLast(2));
    }
}
