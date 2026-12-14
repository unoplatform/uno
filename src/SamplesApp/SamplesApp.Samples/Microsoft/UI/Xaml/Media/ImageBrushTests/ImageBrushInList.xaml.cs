using Uno.UI.Samples.Controls;
using Microsoft.UI.Xaml.Controls;

namespace Uno.UI.Samples.Samples.Shared.Content.UITests
{
	[Sample("Brushes", Description = "List with ImageBrush background in items", IgnoreInSnapshotTests = true)]
	public sealed partial class ImageBrushInList : UserControl
	{
		public ImageBrushInList()
		{
			this.InitializeComponent();
		}

		public ListItem[] SampleItems { get; } = _sampleItems;

		public class ListItem
		{
			public ListItem(string uri)
			{
				Uri = uri;
			}

			public string Uri { get; private set; }

			public static implicit operator ListItem(string uri)
			{
				return new ListItem(uri);
			}
		}

		private static readonly ListItem[] _sampleItems = {
				"https://uno-assets.platform.uno/tests/images/google-doodle-collage-portrait.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-malgudi-days.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-tiki-boats.gif",
				"https://uno-assets.platform.uno/tests/images/google-doodle-watercolor.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-handwriting.gif",
				"https://uno-assets.platform.uno/tests/images/google-doodle-birthday.gif",
				"https://uno-assets.platform.uno/tests/images/google-doodle-new-zealand-ballot.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-city-skyline.png",
				"https://uno-assets.platform.uno/tests/images/google-doodle-plate-of-food.png",
				"https://uno-assets.platform.uno/tests/images/google-doodle-deer.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-back-to-school.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-forest-map.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-classroom.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-rings.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-moon-festival.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-brazil-flag.gif",
				"https://uno-assets.platform.uno/tests/images/google-doodle-gold-pavilion.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-hina-dolls.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-castle-lady.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-celtic-daffodils.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-dancer.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-pink-flowers.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-winter-river.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-knitted-mittens.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-doctor-bag.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-sky-lanterns.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-red-lanterns.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-geisha-umbrella.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-doctors.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-castle-tower.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-rock-pillars.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-colorful-buildings.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-monkeys.jpg",
				"https://uno-assets.platform.uno/tests/images/google-doodle-mendeleev-periodic-table.jpg"
			};
	}
}
