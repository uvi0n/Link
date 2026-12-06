import Foundation
import CryptoKit
import Network
import Security
import ImageIO

struct Invite {
    let host: String
    let port: UInt16
    let pin: Data
    let secret: Data

    init?(_ typed: String, allowTestLoopback: Bool = false) {
        let value = typed.trimmingCharacters(in: .whitespacesAndNewlines)
        let bytes = value.utf8
        guard bytes.count == 89, value.hasPrefix("linc1.") else { return nil }
        let encoded = value.dropFirst(6)
        guard encoded.utf8.allSatisfy({ (65...90).contains($0) || (97...122).contains($0) ||
            (48...57).contains($0) || $0 == 45 || $0 == 95 }),
            let raw = Data(base64Encoded: encoded.replacingOccurrences(of: "-", with: "+")
                .replacingOccurrences(of: "_", with: "/") + "="), raw.count == 62 else { return nil }
        let canonical = raw.base64EncodedString().replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
        guard canonical == encoded else { return nil }
        let a = raw[0], b = raw[1]
        let privateAddress = a == 10 || (a == 172 && (16...31).contains(b)) ||
            (a == 192 && b == 168) || (a == 100 && (64...127).contains(b))
        guard privateAddress || (allowTestLoopback && Array(raw.prefix(4)) == [127, 0, 0, 1]) else { return nil }
        port = (UInt16(raw[4]) << 8) | UInt16(raw[5])
        guard port >= 1024 else { return nil }
        host = raw.prefix(4).map(String.init).joined(separator: ".")
        pin = raw.subdata(in: 6..<38)
        secret = raw.subdata(in: 38..<62)
    }
}

final class Viewer {
    enum Event {
        case approved, frame(CGImage), failed(String)
    }

    private static let maxFrame = 750_000
    private let queue = DispatchQueue(label: "link.macos.viewer")
    private let connection: NWConnection
    private let onEvent: (Event) -> Void
    private var deadline: DispatchWorkItem?
    private var heartbeat: DispatchSourceTimer?
    private var ended = false
    private var sessionLimit: DispatchWorkItem?
    private var newest: CGImage?
    private var displayScheduled = false

    init(_ invite: Invite, onEvent: @escaping (Event) -> Void) {
        self.onEvent = onEvent
        let tls = NWProtocolTLS.Options()
        let pin = invite.pin
        sec_protocol_options_set_min_tls_protocol_version(tls.securityProtocolOptions, .TLSv12)
        sec_protocol_options_set_max_tls_protocol_version(tls.securityProtocolOptions, .TLSv12)
        sec_protocol_options_set_verify_block(tls.securityProtocolOptions, { _, incoming, result in
            let trust = sec_trust_copy_ref(incoming).takeRetainedValue()
            guard let chain = SecTrustCopyCertificateChain(trust) as? [SecCertificate],
                let leaf = chain.first else { result(false); return }
            let actual = Data(SHA256.hash(data: SecCertificateCopyData(leaf) as Data))
            result(zip(pin, actual).reduce(UInt8(0)) { $0 | ($1.0 ^ $1.1) } == 0)
        }, queue)
        let tcp = NWProtocolTCP.Options()
        tcp.noDelay = true
        connection = NWConnection(host: NWEndpoint.Host(invite.host), port: NWEndpoint.Port(rawValue: invite.port)!,
                                  using: NWParameters(tls: tls, tcp: tcp))
        connection.stateUpdateHandler = { [weak self] state in
            guard let self, !self.ended else { return }
            switch state {
            case .ready: self.handshake(invite.secret)
            case .failed(let error), .waiting(let error):
                if case .tls(_) = error { self.finish("Не удалось подтвердить безопасность соединения.") }
                else { self.finish("Не удалось подключиться к ПК. Проверьте сеть и код.") }
            default: break
            }
        }
        queue.async { [weak self] in
            guard let self else { return }
            self.timeout(15, "ПК не ответил. Проверьте сеть и запросите новый код.")
            self.connection.start(queue: self.queue)
        }
    }

    deinit { connection.cancel() }

    func stop() { queue.async { [self] in finish(nil) } }

    private func finish(_ message: String?) {
        guard !ended else { return }
        ended = true
        newest = nil
        deadline?.cancel()
        deadline = nil
        sessionLimit?.cancel()
        sessionLimit = nil
        heartbeat?.cancel()
        heartbeat = nil
        connection.stateUpdateHandler = nil
        connection.cancel()
        if let message { onEvent(.failed(message)) }
    }

    private func timeout(_ delay: TimeInterval, _ message: String) {
        deadline?.cancel()
        let item = DispatchWorkItem { [weak self] in self?.finish(message) }
        deadline = item
        queue.asyncAfter(deadline: .now() + delay, execute: item)
    }

    private func send(_ bytes: Data) {
        connection.send(content: bytes, completion: .contentProcessed { [weak self] error in
            if error != nil { self?.finish("Соединение с ПК прервано.") }
        })
    }

    private func handshake(_ secret: Data) {
        connection.stateUpdateHandler = { [weak self] state in
            switch state {
            case .failed, .waiting: self?.finish("Соединение с ПК прервано.")
            default: break
            }
        }
        timeout(52, "На ПК не подтвердили показ экрана вовремя.")
        send(Data([1, 0, 0, 0, 24]) + secret)
        receiveHeader(waiting: true)
    }

    private func receive(_ size: Int, _ next: @escaping (Data) -> Void) {
        connection.receive(minimumIncompleteLength: size, maximumLength: size) { [weak self] bytes, _, _, error in
            guard let self, !self.ended else { return }
            guard error == nil, let bytes, bytes.count == size else {
                self.finish("Соединение с ПК закрыто.")
                return
            }
            next(bytes)
        }
    }

    private func receiveHeader(waiting: Bool) {
        receive(5) { [weak self] header in
            guard let self else { return }
            let h = [UInt8](header)
            let size = h.dropFirst().reduce(0) { ($0 << 8) | Int($1) }
            if waiting {
                guard h[0] == 2, size == 1 else { self.finish("ПК прислал неверный ответ."); return }
                self.receive(1) { [weak self] verdict in
                    guard let self else { return }
                    switch verdict.first {
                    case 1: self.beginViewing()
                    case 2: self.finish("На Mac доступен только просмотр. На ПК выберите «Только просмотр».")
                    default: self.finish("Показ экрана не разрешён или код устарел.")
                    }
                }
            } else if h[0] == 4 && size == 0 {
                self.frameDeadline()
                self.receiveHeader(waiting: false)
            } else if h[0] == 3 && (11...Self.maxFrame).contains(size) {
                self.receive(size) { [weak self] bytes in
                    guard let self else { return }
                    guard let image = Self.decode(bytes) else {
                        self.finish("Не удалось прочитать кадр экрана.")
                        return
                    }
                    self.deliverLatest(image)
                    self.frameDeadline()
                    self.receiveHeader(waiting: false)
                }
            } else {
                self.finish("ПК прислал неподдерживаемые данные.")
            }
        }
    }

    private static func decode(_ jpeg: Data) -> CGImage? {
        guard jpeg.starts(with: [0xff, 0xd8, 0xff]),
              let source = CGImageSourceCreateWithData(jpeg as CFData, nil),
              let type = CGImageSourceGetType(source), type as String == "public.jpeg",
              CGImageSourceGetCount(source) == 1,
              let info = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
              let w = info[kCGImagePropertyPixelWidth] as? Int,
              let h = info[kCGImagePropertyPixelHeight] as? Int,
              (1...1600).contains(w), (1...900).contains(h) else { return nil }
        return CGImageSourceCreateImageAtIndex(source, 0, [kCGImageSourceShouldCacheImmediately: true] as CFDictionary)
    }

    private func frameDeadline() { timeout(12, "ПК перестал отвечать.") }

    private func beginViewing() {
        onEvent(.approved)
        frameDeadline()
        let limit = DispatchWorkItem { [weak self] in self?.finish("Сеанс завершён по истечении часа.") }
        sessionLimit = limit
        queue.asyncAfter(deadline: .now() + 3600, execute: limit)
        let timer = DispatchSource.makeTimerSource(queue: queue)
        timer.schedule(deadline: .now() + 1, repeating: 1.7)
        timer.setEventHandler { [weak self] in self?.send(Data([4, 0, 0, 0, 0])) }
        heartbeat = timer
        timer.resume()
        receiveHeader(waiting: false)
    }

    private func deliverLatest(_ frame: CGImage) {
        newest = frame
        guard !displayScheduled else { return }
        displayScheduled = true
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            let current = self.queue.sync { () -> CGImage? in
                let frame = self.newest
                self.newest = nil
                self.displayScheduled = false
                return frame
            }
            if let current { self.onEvent(.frame(current)) }
        }
    }
}