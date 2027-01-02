using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Text;

namespace Microsoft.UI.Xaml.Media.Animation
{
	public sealed partial class TimelineCollection : DependencyObjectCollection<Timeline>, IList<Timeline>, IEnumerable<Timeline>
	{
		public TimelineCollection()
		{
		}

		internal TimelineCollection(DependencyObject owner, bool isAutoPropertyInheritanceEnabled)
		{
			IsAutoPropertyInheritanceEnabled = isAutoPropertyInheritanceEnabled;
			this.SetParent(owner);
		}

		public new void Add(Timeline element) => base.Add(element);
	}
}
