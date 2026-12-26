import AppKit
import Security
import SoriAmpCore

/// Last.fm에 들은 곡을 기록(scrobble)
/// API 키와 비밀값은 사용자가 last.fm/api/account/create에서 직접 만들어 넣음
/// 비밀값과 로그인 키는 키체인에 두고, 보내지 못한 기록은 모아 두었다가 다음에 함께 보냄
enum LastFM {
    private static let endpoint = URL(string: "https://ws.audioscrobbler.com/2.0/")!
    private static let defaults = UserDefaults.standard

    static var apiKey: String {
        get { defaults.string(forKey: "lastfm.apiKey") ?? "" }
        set { defaults.set(newValue, forKey: "lastfm.apiKey") }
    }
    static var secret: String { Keychain.get("lastfm.secret") ?? "" }
    private static var sessionKey: String? {
        get { Keychain.get("lastfm.session") }
        set { Keychain.set("lastfm.session", newValue) }
    }
    static var userName: String? { defaults.string(forKey: "lastfm.user") }
    static var enabled: Bool {
        get { defaults.object(forKey: "lastfm.enabled") as? Bool ?? true }
        set { defaults.set(newValue, forKey: "lastfm.enabled") }
    }

    static var isConnected: Bool { sessionKey != nil && !apiKey.isEmpty && !secret.isEmpty }
    private static var active: Bool { enabled && isConnected }

    struct Failure: LocalizedError {
        var code: Int
        var errorDescription: String?
    }

    // MARK: 연결

    /// 브라우저에서 SoriAmp를 허용받은 뒤 로그인 키를 받아 저장함
    static func connect(apiKey key: String, secret sec: String, done: @escaping (String?) -> Void) {
        // 연결이 끝난 뒤에만 저장함: 도중에 취소하거나 실패해도 앞서 넣어 둔 값이 바뀌지 않음
        let key = key.trimmingCharacters(in: .whitespaces), sec = sec.trimmingCharacters(in: .whitespaces)
        call(["method": "auth.getToken"], post: false, key: key, secret: sec) { r in
            guard case .success(let json) = r, let token = json["token"] as? String else {
                done(r.errorText ?? "토큰을 받을 수 없음")
                return
            }
            var c = URLComponents(string: "https://www.last.fm/api/auth/")!
            c.queryItems = [URLQueryItem(name: "api_key", value: key), URLQueryItem(name: "token", value: token)]
            NSWorkspace.shared.open(c.url!)
            Menus.afterMainQueue { finishConnect(token: token, key: key, secret: sec, done: done) }
        }
    }

    private static func finishConnect(token: String, key: String, secret sec: String, done: @escaping (String?) -> Void) {
        let a = NSAlert()
        a.messageText = "브라우저에서 SoriAmp를 허용한 뒤 확인을 누르세요"
        a.informativeText = "Last.fm 페이지의 \"Yes, allow access\"를 누르면 됩니다."
        a.addButton(withTitle: "확인")
        a.addButton(withTitle: "취소")
        NSApp.activate(ignoringOtherApps: true)
        guard a.runModal() == .alertFirstButtonReturn else { done("취소함"); return }
        call(["method": "auth.getSession", "token": token], post: false, key: key, secret: sec) { r in
            guard case .success(let json) = r, let s = json["session"] as? [String: Any],
                  let k = s["key"] as? String else {
                done(r.errorText ?? "허용을 확인할 수 없음")
                return
            }
            guard Keychain.set("lastfm.secret", sec), Keychain.set("lastfm.session", k) else {
                done("로그인 정보를 키체인에 저장할 수 없음")
                return
            }
            apiKey = key
            defaults.set(s["name"] as? String, forKey: "lastfm.user")
            done(nil)
            flush()
        }
    }

    static func disconnect() {
        sessionKey = nil
        defaults.removeObject(forKey: "lastfm.user")
    }

    // MARK: 기록

    static func nowPlaying(artist: String, title: String, album: String?, duration: Double?) {
        guard active else { return }
        var p = ["method": "track.updateNowPlaying", "artist": artist, "track": title]
        if let album, !album.isEmpty { p["album"] = album }
        if let d = duration, d > 0 { p["duration"] = String(Int(d)) }
        call(p, post: true) { _ in }
    }

    static func scrobble(artist: String, title: String, album: String?, duration: Double?, started: Date) {
        guard active else { return }
        var item = ["artist": artist, "track": title, "timestamp": String(Int(started.timeIntervalSince1970))]
        if let album, !album.isEmpty { item["album"] = album }
        if let d = duration, d > 0 { item["duration"] = String(Int(d)) }
        var queue = pending
        queue.append(item)
        pending = Array(queue.suffix(500))
        flush()
    }

    /// 아직 보내지 못한 기록
    private static var pending: [[String: String]] {
        get { (defaults.array(forKey: "lastfm.queue") as? [[String: String]]) ?? [] }
        set { defaults.set(newValue, forKey: "lastfm.queue") }
    }
    private static var flushing = false
    /// 거절된 묶음에서 문제의 기록을 찾으려고 하나씩 보낼 남은 개수
    private static var oneByOne = 0

    /// 모아 둔 기록을 50개씩 보냄
    private static func flush() {
        guard active, !flushing else { return }
        let batch = Array(pending.prefix(oneByOne > 0 ? 1 : 50))
        guard !batch.isEmpty else { return }
        flushing = true
        var p = ["method": "track.scrobble"]
        for (i, item) in batch.enumerated() {
            for (k, v) in item { p["\(k)[\(i)]"] = v }
        }
        call(p, post: true) { r in
            flushing = false
            switch r {
            case .success:
                sent(batch)
            case .failure(let e as Failure):
                switch Scrobble.refusal(e.code) {
                case .reconnect:
                    // 로그인 키가 만료됐거나 API 키가 막힘. 기록은 남겨 두고 다시 연결하게 함
                    disconnect()
                    PlayerController.shared.showFlash("Last.fm 연결이 끊어짐. 환경설정에서 다시 연결하세요", seconds: 5)
                case .drop where batch.count > 1:
                    // 하나가 잘못되면 묶음 전체가 거절되므로 하나씩 보내 그 기록만 버림
                    oneByOne = batch.count
                    flush()
                case .drop:
                    sent(batch)
                case .retry:
                    break
                }
            case .failure:
                break  // 네트워크 문제는 다음 기록 때 다시 보냄
            }
        }
    }

    private static func sent(_ batch: [[String: String]]) {
        pending = Scrobble.remove(batch, from: pending)
        oneByOne = max(0, oneByOne - batch.count)
        flush()
    }

    // MARK: 요청

    private static func call(_ params: [String: String], post: Bool, key: String = apiKey, secret: String = secret,
                             done: @escaping (Result<[String: Any], Error>) -> Void) {
        var p = params
        p["api_key"] = key
        if post, let sk = sessionKey { p["sk"] = sk }
        p["api_sig"] = Scrobble.signature(p, secret: secret)
        p["format"] = "json"
        var req: URLRequest
        if post {
            req = URLRequest(url: endpoint)
            req.httpMethod = "POST"
            req.httpBody = Scrobble.formBody(p)
            req.setValue("application/x-www-form-urlencoded", forHTTPHeaderField: "Content-Type")
        } else {
            var c = URLComponents(url: endpoint, resolvingAgainstBaseURL: false)!
            c.queryItems = p.sorted { $0.key < $1.key }.map { URLQueryItem(name: $0.key, value: $0.value) }
            req = URLRequest(url: c.url!)
        }
        req.timeoutInterval = 20
        req.setValue("SoriAmp/1.0", forHTTPHeaderField: "User-Agent")
        URLSession.shared.dataTask(with: req) { data, _, error in
            let result: Result<[String: Any], Error>
            if let error {
                result = .failure(error)
            } else if let data, let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
                if let code = json["error"] as? Int {
                    result = .failure(Failure(code: code, errorDescription: json["message"] as? String ?? "Last.fm 오류 \(code)"))
                } else {
                    result = .success(json)
                }
            } else {
                result = .failure(Failure(code: -1, errorDescription: "Last.fm 응답을 읽을 수 없음"))
            }
            DispatchQueue.main.async { done(result) }
        }.resume()
    }
}

private extension Result where Failure == Error {
    var errorText: String? {
        if case .failure(let e) = self { return e.localizedDescription }
        return nil
    }
}

/// 앱 전용 키체인 항목(일반 암호)
enum Keychain {
    private static let service = "io.github.leekh4232.soriamp"

    static func get(_ account: String) -> String? {
        let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service,
                                kSecAttrAccount as String: account, kSecReturnData as String: true,
                                kSecMatchLimit as String: kSecMatchLimitOne]
        var out: AnyObject?
        guard SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess, let d = out as? Data else { return nil }
        return String(data: d, encoding: .utf8)
    }

    /// 값을 읽지 않고 있는지만 보므로 접근 허용을 묻는 창이 뜨지 않음
    static func has(_ account: String) -> Bool {
        let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service,
                                kSecAttrAccount as String: account]
        return SecItemCopyMatching(q as CFDictionary, nil) == errSecSuccess
    }

    /// nil이면 지움. 넣거나 지우지 못하면 false
    @discardableResult
    static func set(_ account: String, _ value: String?) -> Bool {
        let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service,
                                kSecAttrAccount as String: account]
        let deleted = SecItemDelete(q as CFDictionary)
        guard let value, !value.isEmpty else { return deleted == errSecSuccess || deleted == errSecItemNotFound }
        var add = q
        add[kSecValueData as String] = Data(value.utf8)
        return SecItemAdd(add as CFDictionary, nil) == errSecSuccess
    }
}
