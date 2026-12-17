// Copyright (c) NEXUS
// Licensed under the MIT License.

using Files.App.Services.Notes;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Nexus.Search.Notes;
using System.Collections.ObjectModel;

namespace Files.App.ViewModels.Notes
{
	/// <summary>A color tag that can be used as a filter.</summary>
	public sealed partial class TagFilterItem(TagViewModel tag) : ObservableObject
	{
		public TagViewModel Tag { get; } = tag;

		public string Name
			=> Tag.Name;

		public Brush Brush { get; } = new SolidColorBrush(ColorHelpers.FromHex(tag.Color));

		private bool _IsChecked;
		public bool IsChecked { get => _IsChecked; set => SetProperty(ref _IsChecked, value); }
	}

	/// <summary>A tagged or noted item of the list.</summary>
	public sealed class OrganizedItemView(OrganizedItem item, IReadOnlyList<TagViewModel> tags)
	{
		public string Path
			=> item.Path;

		public string Name
			=> System.IO.Path.GetFileName(item.Path.TrimEnd('\\'));

		public string Folder
			=> System.IO.Path.GetDirectoryName(item.Path) ?? string.Empty;

		public string Note
			=> item.Note.ReplaceLineEndings(" ");

		public IReadOnlyList<TagFilterItem> Tags { get; } = tags.Select(tag => new TagFilterItem(tag)).ToList();
	}

	/// <summary>
	/// View model of the "Tags and notes" window: every tagged or noted item, filtered by tags, text and folder.
	/// </summary>
	public sealed partial class TagsNotesViewModel : ObservableObject, IDisposable
	{
		private readonly FileNotesService _notes = Ioc.Default.GetRequiredService<FileNotesService>();
		private readonly IFileTagsSettingsService _tagSettings = Ioc.Default.GetRequiredService<IFileTagsSettingsService>();
		private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
		private List<(string Path, IReadOnlyList<string> TagIds)> _tagged = [];

		public TagsNotesViewModel()
		{
			_notes.Index.Changed += Notes_Changed;
			foreach (var tag in _tagSettings.FileTagList)
			{
				var filter = new TagFilterItem(tag);
				filter.PropertyChanged += (_, _) => Apply();
				TagFilters.Add(filter);
			}
		}

		public ObservableCollection<TagFilterItem> TagFilters { get; } = [];

		public ObservableCollection<OrganizedItemView> Items { get; } = [];

		private string _Text = string.Empty;
		public string Text
		{
			get => _Text;
			set
			{
				if (SetProperty(ref _Text, value))
					Apply();
			}
		}

		private string _Folder = string.Empty;
		public string Folder { get => _Folder; set => SetProperty(ref _Folder, value); }

		private bool _OnlyInFolder;
		public bool OnlyInFolder
		{
			get => _OnlyInFolder;
			set
			{
				if (SetProperty(ref _OnlyInFolder, value))
					Apply();
			}
		}

		public bool HasFolder
			=> Folder.Length > 0;

		private string _StatusText = string.Empty;
		public string StatusText { get => _StatusText; private set => SetProperty(ref _StatusText, value); }

		/// <summary>Loads the tagged items and the notes; <paramref name="folder"/> is the folder of the current tab.</summary>
		public async Task LoadAsync(string? folder)
		{
			Folder = folder ?? string.Empty;
			OnPropertyChanged(nameof(HasFolder));
			try
			{
				await _notes.PruneAsync();
				var tagged = await FileTagsHelper.GetDbInstance().GetAllAsync();
				_tagged = tagged.Where(file => file.Tags is { Length: > 0 })
					.Select(file => (file.FilePath, (IReadOnlyList<string>)file.Tags))
					.ToList();
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Could not load the tagged files");
			}

			Apply();
		}

		private void Notes_Changed(object? sender, EventArgs e)
			=> _dispatcher.TryEnqueue(Apply);

		private void Apply()
		{
			var tagIds = TagFilters.Where(f => f.IsChecked).Select(f => f.Tag.Uid).ToList();
			var result = NoteIndex.Filter(_tagged, _notes.Index.Notes, tagIds, Text, OnlyInFolder ? Folder : null);

			Items.Clear();
			foreach (var item in result)
				Items.Add(new(item, _tagSettings.GetTagsByIds(item.TagIds.ToArray())?.ToList() ?? []));

			StatusText = Strings.TagsNotesCount.GetLocalizedFormatResource(result.Count);
		}

		public void Dispose()
			=> _notes.Index.Changed -= Notes_Changed;
	}
}
