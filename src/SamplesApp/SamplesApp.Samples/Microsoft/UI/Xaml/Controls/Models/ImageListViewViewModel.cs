using System.Collections.Generic;
using System.Linq;
using Windows.UI.Core;
using Uno.UI.Samples.UITests.Helpers;

namespace SamplesApp.Windows_UI_Xaml_Controls.Models
{
	internal class ImageListViewViewModel : ViewModelBase
	{
		public ImageListViewViewModel(Private.Infrastructure.UnitTestDispatcherCompat dispatcher) : base(dispatcher)
		{
			SampleItemsLarge = GetSampleItemsLarge();
		}

		public ListItem[] SampleItems { get; } = _sampleItems;

		public ListItem[] SampleItemsLarge { get; }

		private ListItem[] GetSampleItemsLarge()
		{
			IEnumerable<ListItem> items = _sampleItems;
			for (int i = 0; i < 20; i++)
			{
				items = items.Concat(_sampleItems);
			}
			return items.ToArray();
		}

		public class ListItem
		{
			public ListItem(string uri)
			{
				Uri = uri;
			}

			public string Uri { get; private set; }
		}

		private static readonly ListItem[] _sampleItems = new[]{
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-collage-portrait.jpg"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-malgudi-days.jpg"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-tiki-boats.gif"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-watercolor.jpg"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-handwriting.gif"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-birthday.gif"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-new-zealand-ballot.jpg"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-city-skyline.png"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-plate-of-food.png"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-deer.jpg"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-back-to-school.jpg"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-forest-map.jpg"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-classroom.jpg"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-rings.jpg"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-moon-festival.jpg"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-brazil-flag.gif"),
				new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-gold-pavilion.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-hina-dolls.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-castle-lady.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-celtic-daffodils.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-dancer.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-pink-flowers.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-winter-river.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-knitted-mittens.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-doctor-bag.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-sky-lanterns.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-red-lanterns.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-geisha-umbrella.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-doctors.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-castle-tower.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-rock-pillars.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-colorful-buildings.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-monkeys.jpg"),
				 new ListItem("https://uno-assets.platform.uno/tests/images/google-doodle-mendeleev-periodic-table.jpg"),
			};
	}
}
