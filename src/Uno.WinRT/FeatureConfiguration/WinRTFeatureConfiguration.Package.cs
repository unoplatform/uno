#nullable enable

using System;
using System.Collections.Generic;
using System.IO;

namespace Uno;

partial class WinRTFeatureConfiguration
{
	public static class Package
	{
		private static IReadOnlyList<string> _additionalContentRoots = [];

		/// <summary>
		/// Folders searched, in order, for a file of an <c>ms-appx:///</c> URI that the app's install folder does not
		/// have. Each folder must be a fully qualified path. Meant for Skia Desktop, which reads the app's content from
		/// the file system. On Skia for iOS only images are looked up in these folders, and on Skia for Android only
		/// <c>LoadedImageSurface</c> is; on other targets it has no effect.
		/// </summary>
		/// <remarks>
		/// <para>
		/// For a host whose install folder is read-only, such as an MSIX package, and that shows content it only
		/// has at run time: it keeps that content in a folder it can write to and names the folder here. The install
		/// folder is always searched first, so a file the app ships cannot be replaced from these folders. Name only
		/// folders that just the app's user can write to: a file found in one is used as the app's own content.
		/// </para>
		/// <para>
		/// Set it before that content is first requested: a path resolved while no folder was named is kept for the
		/// life of the process. The folders can gain files later: an image that is not found is looked for again,
		/// a font is not. The value is copied when set, and a new value replaces the previous one as a whole.
		/// </para>
		/// </remarks>
		/// <exception cref="ArgumentNullException">The value, or one of its folders, is null.</exception>
		/// <exception cref="ArgumentException">One of the folders is not a fully qualified path.</exception>
		public static IReadOnlyList<string> AdditionalContentRoots
		{
			get => _additionalContentRoots;
			set => _additionalContentRoots = CopyOfValidRoots(value);
		}

		private static IReadOnlyList<string> CopyOfValidRoots(IReadOnlyList<string> roots)
		{
			ArgumentNullException.ThrowIfNull(roots);

			var copy = new string[roots.Count];
			for (var i = 0; i < copy.Length; i++)
			{
				var root = roots[i] ?? throw new ArgumentNullException(nameof(AdditionalContentRoots), "A content root is null.");
				if (!Path.IsPathFullyQualified(root))
				{
					throw new ArgumentException($"The content root '{root}' is not a fully qualified path.", nameof(AdditionalContentRoots));
				}

				copy[i] = root;
			}

			return Array.AsReadOnly(copy);
		}
	}
}
