import SwiftUI

@main
struct LinkApplication: App {
    var body: some Scene {
        WindowGroup("Link") {
            LinkWindow().frame(minWidth: 570, minHeight: 420)
        }
        .defaultSize(width: 840, height: 565)
    }
}

private struct LinkWindow: View {
    @State private var code = ""
    @State private var status = "Сеанс не запущен"
    @State private var viewer: Viewer?
    @State private var image: CGImage?
    @State private var session: UUID?
    @State private var viewing = false
    @FocusState private var inputFocus: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 20) {
            HStack {
                Label("LINK", systemImage: "link")
                    .font(.system(.caption, design: .monospaced, weight: .semibold))
                    .foregroundStyle(.cyan)
                Spacer()
                Text("macOS · Только просмотр").font(.caption).foregroundStyle(.secondary)
                if viewer != nil {
                    Button("Отключиться", role: .destructive, action: stop)
                        .keyboardShortcut(.cancelAction)
                }
            }
            if viewing {
                ZStack {
                    Color.black
                    if let image {
                        Image(decorative: image, scale: 1, orientation: .up)
                            .resizable().scaledToFit()
                    } else {
                        ProgressView("Жду первый кадр…").foregroundStyle(.white)
                    }
                }.clipShape(RoundedRectangle(cornerRadius: 16))
            } else {
                VStack(alignment: .leading, spacing: 14) {
                    Text("Посмотреть экран Windows").font(.largeTitle.bold())
                    Text("Вставьте одноразовый код из Link. На ПК с Windows нужно выбрать «Только просмотр».")
                        .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    SecureField("Код приглашения", text: $code)
                        .textFieldStyle(.roundedBorder)
                        .font(.system(.body, design: .monospaced))
                        .focused($inputFocus)
                        .disabled(viewer != nil)
                        .onChange(of: code) { if $0.count > 128 { code = String($0.prefix(128)) } }
                        .onSubmit(connect)
                    Button("Подключиться", action: connect)
                        .buttonStyle(.borderedProminent).tint(.blue)
                        .disabled(viewer != nil || code.isEmpty)
                }.padding(24).frame(maxWidth: .infinity, alignment: .leading)
                    .background(.white.opacity(0.06), in: RoundedRectangle(cornerRadius: 16))
                Spacer(minLength: 0)
            }
            Text(status).font(.footnote.weight(.medium)).foregroundStyle(.cyan)
            Text("Оба устройства должны быть в одной частной сети или VPN. Доступ к управлению и показ экрана Mac в этой версии недоступны.")
                .font(.footnote).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
        .padding(24)
        .background(Color(red: 0.045, green: 0.066, blue: 0.105))
        .preferredColorScheme(.dark)
        .onAppear { inputFocus = true }
        .onDisappear(perform: stop)
    }

    private func connect() {
        guard viewer == nil, !code.isEmpty else { return }
        guard let invite = Invite(code) else {
            status = "Проверьте код: нужен действующий Link-код для частной сети."
            return
        }
        code = ""
        inputFocus = false
        let id = UUID()
        session = id
        status = "Подключаюсь. Дождитесь подтверждения на ПК…"
        viewer = Viewer(invite) { event in
            DispatchQueue.main.async {
                guard session == id else { return }
                switch event {
                case .approved:
                    viewing = true
                    status = "Показ экрана разрешён на ПК · Только просмотр"
                case .frame(let frame): image = frame
                case .failed(let message): stop(); status = message
                }
            }
        }
    }

    private func stop() {
        session = nil
        viewer?.stop()
        viewer = nil
        viewing = false
        image = nil
        status = "Сеанс не запущен"
    }
}