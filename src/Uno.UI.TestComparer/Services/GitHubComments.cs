using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Uno.UI.TestComparer.Services;

internal sealed record GitHubCommentDto(long Id, string? Body);

/// <summary>
/// Keeps one comment per marker on a PR, reposted on every build so it lands at the bottom of the timeline.
/// </summary>
internal sealed class GitHubComments
{
	private readonly HttpClient _http;
	private readonly string _repository;

	public GitHubComments(string token, string repository)
	{
		_repository = repository;
		_http = new() { BaseAddress = new Uri("https://api.github.com/") };
		_http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("uno-screenshot-compare", "1.0"));
		_http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
		_http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
	}

	/// <summary>
	/// Posts the comment, then deletes the ones earlier builds posted for the same marker.
	/// </summary>
	/// <returns>Whether a comment was posted.</returns>
	public async Task<bool> RepostAsync(int pullRequest, string marker, string body, bool createIfMissing, CancellationToken ct)
	{
		var previous = FindPrevious(await GetAllAsync(pullRequest, ct), marker);
		if (previous.Count == 0 && !createIfMissing)
		{
			return false;
		}

		// Post before deleting, so a failed post leaves the old comment in place.
		using (var created = await _http.PostAsJsonAsync($"repos/{_repository}/issues/{pullRequest}/comments", new { body }, ct))
		{
			created.EnsureSuccessStatusCode();
		}

		foreach (var id in previous)
		{
			using var deleted = await _http.DeleteAsync($"repos/{_repository}/issues/comments/{id}", ct);
			if (!deleted.IsSuccessStatusCode && deleted.StatusCode != System.Net.HttpStatusCode.NotFound)
			{
				Console.WriteLine($"##vso[task.logissue type=warning]Could not delete the previous PR comment {id}: {(int)deleted.StatusCode}");
			}
		}

		return true;
	}

	internal static List<GitHubCommentDto> Parse(ReadOnlySpan<byte> json)
		=> JsonSerializer.Deserialize(json, TestComparerJsonContext.Default.ListGitHubCommentDto) ?? new();

	/// <summary>
	/// Our comments start with the marker; a human reply quoting one doesn't, so it is never deleted.
	/// </summary>
	internal static List<long> FindPrevious(IEnumerable<GitHubCommentDto> comments, string marker)
		=> comments.Where(c => c.Body?.StartsWith(marker, StringComparison.Ordinal) == true).Select(c => c.Id).ToList();

	private async Task<List<GitHubCommentDto>> GetAllAsync(int pullRequest, CancellationToken ct)
	{
		List<GitHubCommentDto> all = new();
		for (var page = 1; ; page++)
		{
			var comments = Parse(await _http.GetByteArrayAsync($"repos/{_repository}/issues/{pullRequest}/comments?per_page=100&page={page}", ct));
			all.AddRange(comments);
			if (comments.Count < 100)
			{
				return all;
			}
		}
	}
}
