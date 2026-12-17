// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Utils.Storage
{
	public sealed partial class StorageHistoryHelpers : IDisposable
	{
		private IStorageHistoryOperations? operations;

		private static SemaphoreSlim semaphore = new SemaphoreSlim(1, 1);

		public StorageHistoryHelpers(IStorageHistoryOperations storageHistoryOperations)
			=> operations = storageHistoryOperations;

		public async Task<ReturnResult> TryUndo()
		{
			var operations = this.operations ?? throw new ObjectDisposedException(nameof(StorageHistoryHelpers));

			if (App.HistoryWrapper.CanUndo())
			{
				if (!await semaphore.WaitAsync(0))
				{
					return ReturnResult.InProgress;
				}
				bool keepHistory = false;
				var history = App.HistoryWrapper.GetCurrentHistory();
				var journal = Ioc.Default.GetService<Files.App.Services.History.OperationHistoryService>();
				try
				{
					// Already undone from the NEXUS history window.
					if (journal?.IsUndone(history) == true)
						return ReturnResult.Success;

					ReturnResult result = await operations.Undo(history);
					keepHistory = result is ReturnResult.Cancelled;
					if (!keepHistory)
						journal?.SetUndone(history, true);

					return result;
				}
				finally
				{
					if (!keepHistory)
						App.HistoryWrapper.DecreaseIndex();

					semaphore.Release();
				}
			}

			return ReturnResult.Cancelled;
		}

		public async Task<ReturnResult> TryRedo()
		{
			var operations = this.operations ?? throw new ObjectDisposedException(nameof(StorageHistoryHelpers));

			if (App.HistoryWrapper.CanRedo())
			{
				if (!await semaphore.WaitAsync(0))
				{
					return ReturnResult.InProgress;
				}
				try
				{
					App.HistoryWrapper.IncreaseIndex();
					var history = App.HistoryWrapper.GetCurrentHistory();
					var result = await operations.Redo(history);
					if (result is ReturnResult.Success or ReturnResult.InProgress)
						Ioc.Default.GetService<Files.App.Services.History.OperationHistoryService>()?.SetUndone(history, false);

					return result;
				}
				finally
				{
					semaphore.Release();
				}
			}

			return ReturnResult.Cancelled;
		}

		public void Dispose()
		{
			operations?.Dispose();
			operations = null;
		}
	}
}
