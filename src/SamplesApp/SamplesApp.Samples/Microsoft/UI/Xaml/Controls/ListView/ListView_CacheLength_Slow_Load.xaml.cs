using Uno;
using Uno.UI.Samples.Controls;
using Microsoft.UI.Xaml.Controls;

namespace SamplesApp.Windows_UI_Xaml_Controls.ListView
{
	[Sample("ListView", Name = "ListView_CacheLength_Slow_Load", IgnoreInSnapshotTests = true, Description = "ListView with slow-loading images, illustrating caching behaviour.")]
	public sealed partial class ListView_CacheLength_Slow_Load : UserControl
	{
		public ListView_CacheLength_Slow_Load()
		{
			this.InitializeComponent();

			MyListView.DataContext = new MyViewModel();
		}


#if __ANDROID__ || __APPLE_UIKIT__
		[Preserve(AllMembers = true)]
#endif
		public class MyViewModel
		{
			public object GoogleBanners => ListView_CacheLength_Slow_Load.GoogleBanners;
		}

		public static UriItem[] GoogleBanners { get; } = new[]{
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-collage-portrait.jpg"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-malgudi-days.jpg"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-tiki-boats.gif"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-watercolor.jpg"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-handwriting.gif"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-birthday.gif"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-new-zealand-ballot.jpg"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-city-skyline.png"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-plate-of-food.png"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-deer.jpg"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-back-to-school.jpg"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-forest-map.jpg"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-classroom.jpg"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-rings.jpg"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-moon-festival.jpg"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-brazil-flag.gif"),
				new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-gold-pavilion.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-hina-dolls.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-castle-lady.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-celtic-daffodils.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-dancer.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-pink-flowers.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-winter-river.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-knitted-mittens.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-doctor-bag.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-sky-lanterns.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-red-lanterns.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-geisha-umbrella.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-doctors.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-castle-tower.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-rock-pillars.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-colorful-buildings.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-monkeys.jpg"),
				 new UriItem("https://uno-assets.platform.uno/tests/images/google-doodle-mendeleev-periodic-table.jpg"),
			};

		public class UriItem
		{
			public UriItem(string uri)
			{
				Uri = uri;
			}

			public string Uri { get; private set; }

			public string Tail => Uri.Substring(Uri.Length - 15);
		}
	}
}
