// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Windows.Input;

namespace Files.App.Services.Network
{
	/// <summary>
	/// An incoming pairing or transfer waiting for the local user's answer.
	/// </summary>
	public sealed partial class LanRequestItem : ObservableObject
	{
		private readonly TaskCompletionSource<bool> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public LanRequestItem(string title, string message, string? code)
		{
			Title = title;
			Message = message;
			Code = code;
			AcceptCommand = new RelayCommand(() => _answer.TrySetResult(true));
			RejectCommand = new RelayCommand(() => _answer.TrySetResult(false));
		}

		public string Title { get; }

		public string Message { get; }

		/// <summary>Pairing code to tell the other user, or null for a transfer.</summary>
		public string? Code { get; }

		public bool HasCode
			=> Code is not null;

		public ICommand AcceptCommand { get; }

		public ICommand RejectCommand { get; }

		/// <summary>Completes with the user's answer, or false when <paramref name="cancellationToken"/> fires.</summary>
		public async Task<bool> WaitForAnswerAsync(CancellationToken cancellationToken)
		{
			using var registration = cancellationToken.Register(() => _answer.TrySetResult(false));
			return await _answer.Task;
		}
	}
}
