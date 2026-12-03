import AppKit
import ScreenPilotCore
import SwiftUI

/// Contenu du panneau ouvert depuis la barre des menus.
struct PanelView: View {
    @EnvironmentObject private var model: AppModel

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            header

            if model.cards.isEmpty {
                Text(model.isBusy ? "Recherche des écrans…" : "Aucun écran externe trouvé.")
                    .font(.callout)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .modifier(CardStyle())
            }

            if model.showAllSlider { AllMonitorsCard() }

            ForEach(model.cards) { card in
                MonitorCardView(card: card)
            }

            Divider().padding(.top, 2)
            footer
        }
        .padding(14)
        .frame(width: 360)
        .onAppear { Task { await model.panelOpened() } }
    }

    private var header: some View {
        HStack(spacing: 6) {
            Text("Écrans").font(.headline)
            if model.isFake {
                Text("simulés").font(.caption).foregroundStyle(.secondary)
            }
            Spacer()
            if model.isBusy { ProgressView().controlSize(.small) }
            IconButton(symbol: "arrow.clockwise", help: "Actualiser") { Task { await model.refresh() } }
            IconButton(symbol: "gearshape", help: "Ouvrir le dossier de la configuration") { model.openConfigFolder() }
        }
    }

    private var footer: some View {
        HStack {
            Text("ScreenPilot").font(.caption).foregroundStyle(.secondary)
            Spacer()
            Button("Quitter") { NSApp.terminate(nil) }
                .buttonStyle(.plain)
                .font(.callout)
                .keyboardShortcut("q")
        }
    }
}

/// Carte « Tous les écrans » : même pourcentage, ou proportionnel.
struct AllMonitorsCard: View {
    @EnvironmentObject private var model: AppModel

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("Tous les écrans").font(.system(size: 13, weight: .semibold))
                Spacer()
                Toggle("Proportionnel", isOn: $model.proportional)
                    .toggleStyle(.switch)
                    .controlSize(.mini)
                    .font(.caption)
            }
            BrightnessRow(value: model.allBrightness) { model.setAllBrightness($0) }
        }
        .modifier(CardStyle())
    }
}

/// Carte d'un écran : nom, luminosité, sources ; grisée sans DDC/CI.
struct MonitorCardView: View {
    @ObservedObject var card: MonitorCardModel

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 10) {
                Image(systemName: "display")
                    .font(.system(size: 15))
                    .foregroundStyle(.secondary)
                VStack(alignment: .leading, spacing: 1) {
                    Text(card.name).font(.system(size: 13, weight: .semibold)).lineLimit(1)
                    if let subtitle = card.subtitle {
                        Text(subtitle).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                    }
                }
                Spacer()
            }

            switch card.status {
            case .ok:
                BrightnessRow(value: card.brightness) { card.userSetBrightness($0) }
                if !card.inputs.isEmpty {
                    FlowLayout(spacing: 6) {
                        ForEach(card.inputs, id: \.code) { input in
                            Chip(
                                title: input.label,
                                selected: card.activeInput == input.code,
                                busy: card.switchingTo == input.code
                            ) {
                                Task { await card.select(input.code) }
                            }
                        }
                    }
                }
                if let error = card.error {
                    Text(error).font(.caption).foregroundStyle(.red).fixedSize(horizontal: false, vertical: true)
                }
            case .unknown:
                Text("Détection du DDC/CI…").font(.caption).foregroundStyle(.secondary)
            case .onOtherSource:
                Text("Sur une autre source.").font(.caption).foregroundStyle(.secondary)
            case .noDdc:
                Text("DDC/CI indisponible : activez-le dans le menu de l'écran. Les docks et adaptateurs le bloquent souvent.")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
        .modifier(CardStyle())
        .opacity(card.status == .noDdc ? 0.65 : 1)
    }
}

/// Soleil, slider, valeur.
struct BrightnessRow: View {
    let value: Double
    let onChange: (Double) -> Void

    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: "sun.min")
                .foregroundStyle(.secondary)
                .accessibilityHidden(true)
            Slider(value: Binding(get: { value }, set: onChange), in: 0...100)
                .controlSize(.small)
                .accessibilityLabel("Luminosité")
            Text("\(Int(value.rounded()))")
                .font(.callout.monospacedDigit())
                .foregroundStyle(.secondary)
                .frame(width: 28, alignment: .trailing)
        }
    }
}

/// Source d'entrée : pastille, pleine quand elle est active.
struct Chip: View {
    let title: String
    let selected: Bool
    let busy: Bool
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack(spacing: 4) {
                if busy { ProgressView().controlSize(.mini) }
                Text(title).lineLimit(1)
            }
            .font(.system(size: 12, weight: selected ? .semibold : .regular))
            .padding(.horizontal, 10)
            .padding(.vertical, 5)
            .foregroundStyle(selected ? Color.white : Color.primary)
            .background(
                RoundedRectangle(cornerRadius: 7, style: .continuous)
                    .fill(selected ? Color.accentColor : Color.primary.opacity(0.08))
            )
            .contentShape(RoundedRectangle(cornerRadius: 7, style: .continuous))
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

struct IconButton: View {
    let symbol: String
    let help: String
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: 12, weight: .medium))
                .frame(width: 26, height: 26)
                .background(Circle().fill(Color.primary.opacity(0.08)))
        }
        .buttonStyle(.plain)
        .help(help)
        .accessibilityLabel(help)
    }
}

/// Module façon Centre de contrôle.
struct CardStyle: ViewModifier {
    func body(content: Content) -> some View {
        content
            .padding(12)
            .background(
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .fill(Color.primary.opacity(0.06))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .strokeBorder(Color.primary.opacity(0.06))
            )
    }
}

/// Pastilles qui passent à la ligne.
struct FlowLayout: Layout {
    var spacing: CGFloat = 6

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let maxWidth = proposal.width ?? .infinity
        var x: CGFloat = 0
        var y: CGFloat = 0
        var rowHeight: CGFloat = 0
        var widest: CGFloat = 0
        for subview in subviews {
            let size = subview.sizeThatFits(.unspecified)
            if x > 0 && x + size.width > maxWidth {
                x = 0
                y += rowHeight + spacing
                rowHeight = 0
            }
            x += size.width + spacing
            widest = max(widest, x - spacing)
            rowHeight = max(rowHeight, size.height)
        }
        return CGSize(width: proposal.width ?? widest, height: y + rowHeight)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var x = bounds.minX
        var y = bounds.minY
        var rowHeight: CGFloat = 0
        for subview in subviews {
            let size = subview.sizeThatFits(.unspecified)
            if x > bounds.minX && x + size.width > bounds.maxX {
                x = bounds.minX
                y += rowHeight + spacing
                rowHeight = 0
            }
            subview.place(at: CGPoint(x: x, y: y), proposal: ProposedViewSize(size))
            x += size.width + spacing
            rowHeight = max(rowHeight, size.height)
        }
    }
}
