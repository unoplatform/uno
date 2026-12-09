using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Uno.UI.TestComparer.Services;

/// <summary>
/// Keeps one comment per marker on a PR, edited in place on every build.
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

	/// <returns>Whether a comment was created or updated.</returns>
	public async Task<bool> UpsertAsync(int pullRequest, string marker, string body, bool createIfMissing, CancellationToken ct)
	{
		var existing = await FindAsync(pullRequest, marker, ct);
		if (existing is { } id)
		{
			using var response = await _http.PatchAsJsonAsync($"repos/{_repository}/issues/comments/{id}", new { body }, ct);
			response.EnsureSuccessStatusCode();
			return true;
		}

		if (!createIfMissing)
		{
			return false;
		}

		using var created = await _http.PostAsJsonAsync($"repos/{_repository}/issues/{pullRequest}/comments", new { body }, ct);
		created.EnsureSuccessStatusCode();
		return true;
	}

	private async Task<long?> FindAsync(int pullRequest, string marker, CancellationToken ct)
	{
		long? found = null;
		for (var page = 1; ; page++)
		{
			using var doc = JsonDocument.Parse(await _http.GetByteArrayAsync($"repos/{_repository}/issues/{pullRequest}/comments?per_page=100&page={page}", ct));
			var comments = doc.RootElement.EnumerateArray().ToList();
			foreach (var comment in comments)
			{
				if (comment.GetProperty("body").GetString()?.Contains(marker, StringComparison.Ordinal) == true)
				{
					found = comment.GetProperty("id").GetInt64();
				}
			}

			if (comments.Count < 100)
			{
				return found;
			}
		}
	}
}
