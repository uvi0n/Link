import Foundation
import Darwin

@main
struct ViewerTest {
    static func main() {
        let args = CommandLine.arguments
        guard args.count == 3 else { Darwin.exit(2) }
        let scenario = args[2]
        let code = args[1]
        guard Invite(code) == nil,
              let invite = Invite(code, allowTestLoopback: true),
              Invite(String(code.dropLast()), allowTestLoopback: true) == nil else { Darwin.exit(3) }
        var approved = false
        let viewer = Viewer(invite) { event in
            switch event {
            case .approved:
                guard scenario == "frame" || scenario == "too-big" else { Darwin.exit(4) }
                approved = true
            case .frame(let image):
                Darwin.exit(approved && scenario == "frame" && image.width == 16 && image.height == 16 ? 0 : 5)
            case .failed(let reason):
                let ok: Bool
                switch scenario {
                case "denied": ok = reason.contains("не разрешён")
                case "control": ok = reason.contains("«Только просмотр»")
                case "pin": ok = reason.contains("безопасность")
                case "too-big": ok = reason.contains("неподдерживаемые")
                case "before-consent": ok = reason.contains("неверный ответ")
                default: ok = false
                }
                if !ok { fputs(reason + "\n", stderr) }
                Darwin.exit(ok && approved == (scenario == "too-big") ? 0 : 6)
            }
        }
        withExtendedLifetime(viewer) { RunLoop.main.run(until: Date(timeIntervalSinceNow: 15)) }
        Darwin.exit(7)
    }
}