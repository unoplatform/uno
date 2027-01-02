// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference panel.cpp, tag winui3/release/2.7.2, commit 1b5b1a0cc

#nullable enable

using System;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

partial class Panel
{
	internal int PanelGetClosestIndexSlow(Point location)
	{
		float shortestDistance = float.MaxValue;
		uint index = uint.MaxValue;
		uint cKids = 0;

		// naive implementation that knows nothing about internals, but just looks at where a
		// child has been arranged. It will cost N.
		// it does not involve transforms.

		// the algorithm is simply to find the closest point on the bounding rect of the item
		// to the passed in point.
		// 1. see if there is a straight line on x-axis
		// 2. see if there is a straight line on y-axis
		// both: we can short-circuit the algorithm since we are within the item.
		//       (currently I do not care about multiple items taking up the same space).
		// single: that is the shortest distance
		// none  : find the closest edge and calculate the distance

		int pReturnValue = -1;

		var pCollection = Children;
		if (pCollection is not null)
		{
			// only do this if we have children
			cKids = (uint)pCollection.Count;

			for (uint i = 0; i < cKids; i++)
			{
				float x1 = 0.0f;
				float y1 = 0.0f;
				float x2 = 0.0f;
				float y2 = 0.0f;
				float distance = float.MaxValue;

				var pChild = pCollection[(int)i];

				x1 = pChild.ActualOffset.X;
				y1 = pChild.ActualOffset.Y;
				x2 = x1 + pChild.ActualSize.X;
				y2 = y1 + pChild.ActualSize.Y;

				// short circuit - point is located within boundaries
				if (x1 <= location.X && location.X <= x2 &&
					y1 <= location.Y && location.Y <= y2)
				{
					// we have found a great point
					distance = 0.0f;
				}
				else
				{
					// straight line up/down from point would intersect the x-axis of the bounds
					if (x1 <= location.X && location.X <= x2)
					{
						// so the shortest distance would be the distance in the y direction
						distance = Math.Abs((float)location.Y - y1);
						distance = Math.Min(Math.Abs((float)location.Y - y2), distance);
					}
					else if (y1 <= location.Y && location.Y <= y2)
					{
						// so the shortest distance would be the distance in the x direction
						distance = Math.Abs((float)location.X - x1);
						distance = Math.Min(Math.Abs((float)location.X - x2), distance);
					}
					else if ((Math.Abs((float)location.X - x1) < shortestDistance || Math.Abs((float)location.X - x2) < shortestDistance) &&
							  (Math.Abs((float)location.Y - y1) < shortestDistance || Math.Abs((float)location.Y - y2) < shortestDistance))
					{
						// need to find the point on the bounds that is closest and then
						// calculate the distance.

						// the if-condition above makes sure we only undertake this calculation if we have a chance of being smaller

						float a = Math.Min(Math.Abs((float)location.X - x1), Math.Abs((float)location.X - x2));
						float b = Math.Min(Math.Abs((float)location.Y - y1), Math.Abs((float)location.Y - y2));
						distance = MathF.Sqrt(a * a + b * b);
					}
				}

				// update
				if (distance < shortestDistance)
				{
					shortestDistance = distance;
					index = i;
					if (distance == 0.0f)
					{
						break;
					}
				}
			}
		}

		// set the returnvalue if we found something
		if (index <= cKids)
		{
			pReturnValue = (int)index;
		}

		return pReturnValue;
	}
}
