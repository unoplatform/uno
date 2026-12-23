using System;

namespace Microsoft.UI.Xaml.Automation
{
	public partial class ElementNotAvailableException : Exception
	{
		private const int E_ELEMENTNOTAVAILABLE = unchecked((int)0x802B001F);

		public ElementNotAvailableException()
		{
			HResult = E_ELEMENTNOTAVAILABLE;
		}

		public ElementNotAvailableException(string message) : base(message)
		{
			HResult = E_ELEMENTNOTAVAILABLE;
		}

		public ElementNotAvailableException(string message, Exception innerException) : base(message, innerException)
		{
			HResult = E_ELEMENTNOTAVAILABLE;
		}
	}
}
