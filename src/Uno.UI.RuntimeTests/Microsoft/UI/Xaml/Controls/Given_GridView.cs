using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Markup;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_GridView
{
	private sealed class IncrementalSource : ObservableCollection<int>, ISupportIncrementalLoading
	{
		private const int Total = 300;

		public List<uint> Requests { get; } = new();

		public bool HasMoreItems => Count < Total;

		public IAsyncOperation<LoadMoreItemsResult> LoadMoreItemsAsync(uint count)
			=> AsyncInfo.Run(async _ =>
			{
				Requests.Add(count);
				await Task.Delay(150);

				var toLoad = (uint)Math.Min(Math.Max(count, 10), Total - Count);
				for (var i = 0; i < toLoad; i++)
				{
					Add(Count);
				}

				return new LoadMoreItemsResult { Count = toLoad };
			});
	}

	[TestMethod]
	public async Task When_Incremental_Source_Then_Initial_Requests()
	{
		var source = new IncrementalSource();
		var grid = new GridView
		{
			Width = 990,
			Height = 220,
			ItemTemplate = (DataTemplate)XamlReader.Load("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Border Width='104' Height='72' /></DataTemplate>"),
			ItemsSource = source,
		};

		await UITestHelper.Load(grid, _ => grid.ContainerFromIndex(0) is not null);

		// Wait until the list stops asking for more.
		var requests = -1;
		while (requests != source.Requests.Count)
		{
			requests = source.Requests.Count;
			await Task.Delay(1000);
		}

		// 10 columns by 3 rows fit the viewport, times the default DataFetchSize of 3 pages.
		Assert.AreEqual("1,1,90", string.Join(",", source.Requests));
	}
}
