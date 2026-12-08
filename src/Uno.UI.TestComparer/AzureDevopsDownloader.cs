using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.TeamFoundation.Build.WebApi;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;
using Newtonsoft.Json;
using Refit;

namespace Uno.UI.TestComparer
{
	class AzureDevopsDownloader
	{
		private readonly string _pat;
		private readonly string _collectionUri;

		public AzureDevopsDownloader(string pat, string collectionUri)
		{
			_pat = pat;
			_collectionUri = collectionUri;
		}

		public async Task<string[]> DownloadArtifacts(string basePath,
									  string project,
									  string definitionName,
									  string artifactName,
									  string sourceBranch,
									  string targetBranchName,
									  int buildId,
									  int runLimit)
		{
			Directory.CreateDirectory(basePath);

			var connection = new VssConnection(new Uri(_collectionUri), new VssBasicCredential(string.Empty, _pat));

			var client = await connection.GetClientAsync<BuildHttpClient>();

			if (!targetBranchName.StartsWith("refs/heads/"))
			{
				targetBranchName = "refs/heads/" + targetBranchName;
			}

			Helpers.WriteLineWithTime($"Getting definitions ({basePath}, {project}, {definitionName}, {artifactName}, {sourceBranch}, {targetBranchName}, {buildId}, {runLimit})");
			var definitions = await client.GetDefinitionsAsync(project, name: definitionName);

			Helpers.WriteLineWithTime("Getting builds");
			var builds = await client.GetBuildsAsync(
				project,
				definitions: new[] { definitions.First().Id },
				branchName: targetBranchName,
				top: runLimit,
				queryOrder: BuildQueryOrder.FinishTimeDescending,
				statusFilter: BuildStatus.Completed,
				resultFilter: BuildResult.Succeeded);

			var currentBuild = await client.GetBuildAsync(project, buildId);

			var suceededBuilds = builds
				.Distinct(new BuildComparer())
				.OrderBy(b => b.FinishTime)
				.Concat(new[] { currentBuild });

			string BuildArtifactPath(Build build)
				=> Path.Combine(basePath, $@"artifacts\{build.LastChangedDate:yyyyMMdd-hhmmss}-{build.Id}");

			foreach (var build in suceededBuilds)
			{
				var fullPath = BuildArtifactPath(build);

				if (!Directory.Exists(fullPath))
				{
					var tempFile = Path.GetTempFileName();

					var artifacts = await client.GetArtifactsAsync(project, build.Id);

					if (artifacts.Any(a => a.Name == artifactName))
					{
						if (!await TryDownloadArtifactZip(client, project, build.Id, artifactName, tempFile))
						{
							if (build.Id == buildId)
							{
								throw new InvalidOperationException($"Could not download a valid {artifactName} archive for the current build {build.Id}");
							}

							// A baseline that can't be fetched only narrows the comparison; it must not fail the build.
							Console.WriteLine($"##vso[task.logissue type=warning]Skipping baseline build {build.Id}: its {artifactName} archive could not be downloaded intact.");
							continue;
						}

						Helpers.WriteLineWithTime($"Extracting artifact for build {build.Id}");

						fullPath = fullPath.Replace("\\\\", "\\");

						using (var archive = ZipFile.OpenRead(tempFile))
						{
							foreach (var entry in archive.Entries)
							{
								var outPath = Path.Combine(fullPath, entry.FullName.Replace("/", "\\"));

								if (outPath.EndsWith("\\"))
								{
									Directory.CreateDirectory(@"\\?\" + outPath);
								}
								else
								{
									using (var stream = entry.Open())
									{
										using (var outStream = File.OpenWrite(@"\\?\" + outPath))
										{
											await stream.CopyToAsync(outStream);
										}
									}
								}
							}
						}
					}
					else
					{
						Helpers.WriteLineWithTime($"Skipping download artifact for build {build.Id} (The artifact {artifactName} cannot be found)");
					}
				}
				else
				{
					Helpers.WriteLineWithTime($"Skipping already downloaded build {build.Id} artifacts");
				}
			}

			return suceededBuilds.Select(BuildArtifactPath).ToArray();
		}

		private static async Task<bool> TryDownloadArtifactZip(BuildHttpClient client, string project, int buildId, string artifactName, string targetFile)
		{
			const int MaxAttempts = 3;

			for (var attempt = 1; attempt <= MaxAttempts; attempt++)
			{
				Helpers.WriteLineWithTime($"Getting artifact for build {buildId} (attempt {attempt}/{MaxAttempts})");

				try
				{
					using (var stream = await client.GetArtifactContentZipAsync(project, buildId, artifactName))
					using (var f = File.Create(targetFile))
					{
						await stream.CopyToAsync(f);
					}

					// The artifact service can end the stream early without an error, leaving a zip with no central directory.
					ZipFile.OpenRead(targetFile).Dispose();

					return true;
				}
				catch (Exception e) when (e is InvalidDataException or IOException or HttpRequestException or TaskCanceledException)
				{
					Helpers.WriteLineWithTime($"Artifact download for build {buildId} failed: {e.GetType().Name}: {e.Message}");

					if (attempt < MaxAttempts)
					{
						await Task.Delay(TimeSpan.FromSeconds(10 * attempt));
					}
				}
			}

			return false;
		}

		private class BuildComparer : IEqualityComparer<Build>
		{
			public bool Equals(Build x, Build y) => x.Id == y.Id;
			public int GetHashCode(Build obj) => obj.Id.GetHashCode();
		}

	}
}
