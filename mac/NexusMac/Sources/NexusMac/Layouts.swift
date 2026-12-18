import SwiftUI

/// Details layout: sortable columns.
struct ListContent: View {
    @Bindable var pane: PaneModel

    var body: some View {
        Table(pane.visibleItems, selection: $pane.selection, sortOrder: $pane.sortOrder) {
            TableColumn("Nom", value: \.name, comparator: .localizedStandard) { item in
                HStack(spacing: 6) {
                    Image(nsImage: IconCache.icon(for: item.url)).resizable().frame(width: 16, height: 16)
                    Text(item.name).lineLimit(1)
                    ForEach(item.tags, id: \.self) { tag in
                        Circle().fill(Tags.color(tag)).frame(width: 8, height: 8).help(tag)
                    }
                }
                .opacity(item.isHidden ? 0.55 : 1)
                .draggable(item.url)
            }
            .width(min: 180, ideal: 320)
            TableColumn("Modifie le", value: \.modified) { item in
                Text(item.modified.shortText).foregroundStyle(.secondary)
            }
            .width(min: 110, ideal: 150)
            TableColumn("Taille", value: \.size) { item in
                Text(item.sizeText).foregroundStyle(.secondary).monospacedDigit()
            }
            .width(min: 60, ideal: 80)
            TableColumn("Type", value: \.kind) { item in
                Text(item.kind).foregroundStyle(.secondary).lineLimit(1)
            }
            .width(min: 80, ideal: 140)
            TableColumn("Cree le", value: \.created) { item in
                Text(item.created.shortText).foregroundStyle(.secondary)
            }
            .width(min: 110, ideal: 150)
        }
        .contextMenu(forSelectionType: URL.self) { urls in
            ItemMenu(pane: pane, urls: urls)
        } primaryAction: { urls in
            pane.selection = urls
            pane.openSelection()
        }
    }
}

/// Icons layout.
struct GridContent: View {
    @Bindable var pane: PaneModel
    @AppStorage("gridIconSize") private var iconSize = 64.0

    var body: some View {
        ScrollView {
            LazyVGrid(columns: [GridItem(.adaptive(minimum: iconSize + 40), spacing: 8)], spacing: 10) {
                ForEach(pane.visibleItems) { item in
                    let selected = pane.selection.contains(item.url)
                    VStack(spacing: 4) {
                        Image(nsImage: IconCache.icon(for: item.url))
                            .resizable().frame(width: iconSize, height: iconSize)
                        Text(item.name)
                            .font(.caption)
                            .lineLimit(2)
                            .multilineTextAlignment(.center)
                            .padding(.horizontal, 3)
                            .background(selected ? Color.accentColor.opacity(0.8) : .clear, in: RoundedRectangle(cornerRadius: 4))
                            .foregroundStyle(selected ? .white : .primary)
                    }
                    .padding(6)
                    .frame(width: iconSize + 40)
                    .background(selected ? Color.accentColor.opacity(0.15) : .clear, in: RoundedRectangle(cornerRadius: 6))
                    .opacity(item.isHidden ? 0.55 : 1)
                    .contentShape(Rectangle())
                    .onTapGesture(count: 2) { pane.open(item) }
                    .onTapGesture { select(item) }
                    .draggable(item.url)
                    .contextMenu {
                        let urls = selected ? pane.selection : [item.url]
                        ItemMenu(pane: pane, urls: urls)
                            .onAppear { if !selected { pane.selection = [item.url] } }
                    }
                }
            }
            .padding(10)
        }
        .contentShape(Rectangle())
        .onTapGesture { pane.selection.removeAll() }
        .contextMenu { ItemMenu(pane: pane, urls: []) }
        .safeAreaInset(edge: .bottom) {
            HStack {
                Spacer()
                Slider(value: $iconSize, in: 32...160).frame(width: 140).controlSize(.mini)
            }
            .padding(.horizontal, 10)
        }
    }

    private func select(_ item: FileItem) {
        let flags = NSEvent.modifierFlags
        if flags.contains(.command) {
            if pane.selection.contains(item.url) { pane.selection.remove(item.url) } else { pane.selection.insert(item.url) }
        } else if flags.contains(.shift), let anchor = pane.selection.first,
                  let from = pane.visibleItems.firstIndex(where: { $0.url == anchor }),
                  let to = pane.visibleItems.firstIndex(where: { $0.url == item.url }) {
            pane.selection = Set(pane.visibleItems[min(from, to)...max(from, to)].map(\.url))
        } else {
            pane.selection = [item.url]
        }
    }
}

/// Columns layout (like the Finder): one column per folder of the path.
struct ColumnsContent: View {
    @Bindable var pane: PaneModel

    var body: some View {
        ScrollViewReader { proxy in
            ScrollView(.horizontal) {
                HStack(spacing: 0) {
                    ForEach(Array(folders.enumerated()), id: \.element) { index, folder in
                        ColumnList(pane: pane, folder: folder, highlighted: index + 1 < folders.count ? folders[index + 1] : nil)
                            .frame(width: 230)
                            .id(folder)
                        Divider()
                    }
                }
            }
            .onChange(of: pane.url) { _, url in
                withAnimation { proxy.scrollTo(url, anchor: .trailing) }
            }
            .onAppear { proxy.scrollTo(pane.url, anchor: .trailing) }
        }
    }

    /// The folders from the start of the chain down to the current folder.
    private var folders: [URL] {
        let home = URL(fileURLWithPath: NSHomeDirectory())
        let root = pane.url.path.hasPrefix(home.path) ? home : URL(fileURLWithPath: "/")
        var list: [URL] = []
        var current = pane.url
        while true {
            list.insert(current, at: 0)
            if current.path == root.path || current.path == "/" { break }
            current = current.deletingLastPathComponent()
        }
        return list
    }
}

struct ColumnList: View {
    let pane: PaneModel
    let folder: URL
    let highlighted: URL?
    @State private var items: [FileItem] = []

    var body: some View {
        List(items, selection: Binding(
            get: { folder == pane.url ? pane.selection : Set(highlighted.map { [$0] } ?? []) },
            set: { picked in
                guard let first = picked.first.flatMap({ url in items.first { $0.url == url } }) else { return }
                if picked.count == 1 && first.isBrowsable {
                    pane.navigate(to: first.url)
                } else {
                    if folder != pane.url { pane.navigate(to: folder) }
                    pane.selection = picked
                }
            })
        ) { item in
            HStack(spacing: 6) {
                Image(nsImage: IconCache.icon(for: item.url)).resizable().frame(width: 16, height: 16)
                Text(item.name).lineLimit(1)
                Spacer()
                if item.isBrowsable { Image(systemName: "chevron.right").foregroundStyle(.tertiary) }
            }
            .draggable(item.url)
            .tag(item.url)
        }
        .contextMenu(forSelectionType: URL.self) { urls in
            ItemMenu(pane: pane, urls: urls)
        } primaryAction: { urls in
            if let url = urls.first, let item = items.first(where: { $0.url == url }) { pane.open(item) }
        }
        .task(id: "\(folder.path)|\(pane.showHidden)|\(pane.items.count)") { load() }
    }

    private func load() {
        let hidden = pane.showHidden
        let urls = (try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: FileItem.keys,
                                                                   options: hidden ? [] : [.skipsHiddenFiles])) ?? []
        items = urls.map(FileItem.init(url:)).sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }
}
