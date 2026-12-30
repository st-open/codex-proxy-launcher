import AppKit
import SQLite3
import SwiftUI

let home = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".codex")
let blue = Color(red: 0.13, green: 0.40, blue: 0.87)
let mint = Color(red: 0.16, green: 0.86, blue: 0.68)
let hours = [1, 6, 24, 72]
let df: DateFormatter = {
  let f = DateFormatter()
  f.dateFormat = "HH:mm:ss"
  return f
}()
func stamp(_ date: Date) -> String {
  if Calendar.current.isDateInToday(date) { return df.string(from: date) }
  return date.formatted(.dateTime.month(.twoDigits).day().hour().minute())
}
enum Kind: Int {
  case ws = 1
  case http, fail, fallback, connecting, request, post
  var label: String {
    ["", "WS 握手成功", "HTTP 响应", "WS 连接失败", "回退至 HTTP", "WS 连接中", "WS 请求", "HTTP 请求"][rawValue]
  }
  var symbol: String {
    [
      "", "checkmark.circle.fill", "arrow.up.arrow.down", "xmark.circle.fill",
      "arrow.turn.down.right", "ellipsis.circle", "waveform.path.ecg", "arrow.up.arrow.down",
    ][rawValue]
  }
  var color: Color {
    switch self {
    case .ws: return .teal
    case .request, .connecting: return blue
    case .fail: return .red
    default: return .orange
    }
  }
}
struct Event: Identifiable {
  let id: Int64, time: Date, thread: String, kind: Kind
}
struct Title: Decodable {
  let id: String
  let thread_name: String
}
class Reader {
  var last: Int64 = 0, cache = [Event]()
  func load() throws -> ([Event], [String: String]) {
    var db: OpaquePointer?
    var s: OpaquePointer?
    defer {
      sqlite3_finalize(s)
      sqlite3_close(db)
    }
    guard
      sqlite3_open_v2(
        home.appendingPathComponent("logs_2.sqlite").path, &db, SQLITE_OPEN_READONLY, nil) == 0
    else { throw CocoaError(.fileReadUnknown) }
    sqlite3_busy_timeout(db, 300)
    let sql = """
      SELECT id,ts,coalesce(thread_id,''),CASE
      WHEN target='codex_api::endpoint::responses_websocket' THEN CASE
      WHEN instr(feedback_log_body,'successfully connected to Responses WebSocket') THEN 1
      WHEN instr(feedback_log_body,'failed to connect to Responses WebSocket') THEN 3
      WHEN instr(feedback_log_body,'connecting to Responses WebSocket') THEN 5 END
      WHEN target='codex_core::client' AND instr(feedback_log_body,'falling back to HTTP') THEN 4
      WHEN target='codex_http_client::client' AND instr(feedback_log_body,'transport="responses_http"') THEN 2
      WHEN target='feedback_tags' AND instr(feedback_log_body,'transport="responses_websocket"') AND instr(feedback_log_body,'websocket.warmup=false') THEN 6
      WHEN target='feedback_tags' AND instr(feedback_log_body,'transport="responses_http"') THEN 7 END AS kind
      FROM logs WHERE id>? AND ts>=unixepoch()-259200 AND target IN ('codex_api::endpoint::responses_websocket','codex_core::client','codex_http_client::client','feedback_tags') AND kind IS NOT NULL ORDER BY id
      """
    guard sqlite3_prepare_v2(db, sql, -1, &s, nil) == 0 else {
      throw CocoaError(.fileReadCorruptFile)
    }
    sqlite3_bind_int64(s, 1, last)
    var added = [Event]()
    while true {
      let rc = sqlite3_step(s)
      if rc == SQLITE_DONE { break }
      guard rc == SQLITE_ROW, let k = Kind(rawValue: Int(sqlite3_column_int(s, 3))) else {
        throw CocoaError(.fileReadUnknown)
      }
      added.append(
        Event(
          id: sqlite3_column_int64(s, 0),
          time: Date(timeIntervalSince1970: sqlite3_column_double(s, 1)),
          thread: String(cString: sqlite3_column_text(s, 2)), kind: k))
    }
    if let n = added.last { last = n.id }
    cache = Array(
      (added.reversed() + cache).prefix(12000).filter { $0.time.timeIntervalSinceNow >= -259200 })
    var titles = [String: String]()
    if let data = try? Data(contentsOf: home.appendingPathComponent("session_index.jsonl")) {
      for line in data.split(separator: 10) {
        if let t = try? JSONDecoder().decode(Title.self, from: Data(line)), !t.thread_name.isEmpty {
          titles[t.id] = t.thread_name
        }
      }
    }
    return (cache, titles)
  }
}
func validPort(_ text: String) -> Int? {
  guard let p = Int(text), String(p) == text, (1...65535).contains(p) else { return nil }
  return p
}
func probe(_ port: Int) -> Bool {
  let p = Process()
  p.executableURL = URL(fileURLWithPath: "/usr/bin/nc")
  p.arguments = ["-z", "-G", "1", "127.0.0.1", String(port)]
  p.standardError = FileHandle.nullDevice
  do {
    try p.run()
    p.waitUntilExit()
    return p.terminationStatus == 0
  } catch { return false }
}
func environment(_ port: Int) -> [String: String] {
  var e = [String: String]()
  for key in ["HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY"] {
    let value = key == "NO_PROXY" ? "localhost,127.0.0.1,::1" : "http://127.0.0.1:\(port)"
    e[key] = value
    e[key.lowercased()] = value
  }
  return e
}
enum HTTPMode {
  static let key = "launcher_http"
  static let first = "model_provider = \"launcher_http\"\n"
  static let block =
    "\n[model_providers.launcher_http]\nname = \"OpenAI\"\nwire_api = \"responses\"\nrequires_openai_auth = true\nsupports_websockets = false\n"
  static let config = home.appendingPathComponent("config.toml")
  static func state(_ raw: String) -> Bool? {
    if raw.hasPrefix(first), raw.contains(block) { return true }
    if raw.contains(key)
      || raw.range(
        of: #"(?m)^\s*["']?(model_provider|profile)["']?\s*="#, options: .regularExpression) != nil
    {
      return nil
    }
    return false
  }
  static func changed(_ raw: String, on: Bool) -> String? {
    guard state(raw) == !on else { return nil }
    if on { return first + raw + block }
    guard let r = raw.range(of: block) else { return nil }
    var text = raw
    text.removeSubrange(r)
    return String(text.dropFirst(first.count))
  }
  static func status(_ url: URL = config) -> Bool? {
    guard let text = try? String(contentsOf: url, encoding: .utf8) else { return nil }
    return state(text)
  }
  static func apply(_ on: Bool, to url: URL = config) throws {
    let fm = FileManager.default
    let attrs = try fm.attributesOfItem(atPath: url.path)
    guard attrs[.type] as? FileAttributeType == .typeRegular,
      let data = try? Data(contentsOf: url), let raw = String(data: data, encoding: .utf8),
      let result = changed(raw, on: on)
    else { throw CocoaError(.fileWriteNoPermission) }
    let dir = url.deletingLastPathComponent()
    let backup = dir.appendingPathComponent("config.toml.before-launcher-http")
    let temp = dir.appendingPathComponent(".launcher-\(UUID().uuidString)")
    defer { try? fm.removeItem(at: temp) }
    func save(_ bytes: Data, _ target: URL) throws {
      guard
        fm.createFile(atPath: target.path, contents: bytes, attributes: [.posixPermissions: 0o600])
      else { throw CocoaError(.fileWriteUnknown) }
    }
    try save(Data(result.utf8), temp)
    if on && !fm.fileExists(atPath: backup.path) { try save(data, backup) }
    guard try Data(contentsOf: url) == data else { throw CocoaError(.fileWriteFileExists) }
    guard rename(temp.path, url.path) == 0 else { throw CocoaError(.fileWriteUnknown) }
  }
}

class Model: ObservableObject {
  let reader = Reader()
  @Published var events = [Event]()
  @Published var titles = [String: String]()
  @Published var ready: Bool?
  @Published var updated = Date()
  @Published var error = false
  @Published var port = UserDefaults.standard.integer(forKey: "proxyPort")
  @Published var range = UserDefaults.standard.integer(forKey: "hours")
  @Published var pid: Int32 = 0
  @Published var launched: Int32 = 0
  @Published var used = 0
  @Published var notice = ""
  var busy = false
  init() {
    if !(1...65535).contains(port) { port = 7890 }
    if !hours.contains(range) { range = 24 }
  }
  var running: NSRunningApplication? {
    NSRunningApplication.runningApplications(withBundleIdentifier: "com.openai.codex").first
  }
  var scoped: [Event] {
    events.prefix(while: { $0.time.timeIntervalSince(updated) >= Double(-range * 3600) }).map { $0 }
  }
  func named(_ e: Event) -> Bool {
    guard let t = titles[e.thread] else { return false }
    return t != "Guardian review"
  }
  func title(_ e: Event) -> String {
    e.thread.isEmpty ? "未关联会话的事件" : titles[e.thread] ?? "未命名会话 · " + e.thread.prefix(8)
  }
  var note: String {
    if !notice.isEmpty { return notice }
    if pid == 0 { return "ChatGPT 未运行，启动时将使用右侧端口。" }
    if pid == launched {
      return used == port ? "本次启动已指定端口 \(used)，实际传输见下方记录。" : "当前启动端口为 \(used)，新设置下次启动生效。"
    }
    return "ChatGPT 已运行。要应用代理，请先在 ChatGPT 中按 ⌘Q 退出。"
  }
  func refresh() {
    guard !busy else { return }
    busy = true
    httpMode = HTTPMode.status()
    let n = port
    DispatchQueue.global(qos: .utility).async { [self] in
      let result = try? reader.load()
      let ok = probe(n)
      DispatchQueue.main.async { [self] in
        busy = false
        if n != port {
          refresh()
          return
        }
        if let (rows, names) = result {
          events = rows
          titles = names
        }
        error = result == nil
        ready = ok
        updated = Date()
        pid = running?.processIdentifier ?? 0
      }
    }
  }
  @Published var httpMode: Bool? = HTTPMode.status()
  func chooseTransport() {
    httpMode = HTTPMode.status()
    let a = NSAlert()
    guard let current = httpMode else {
      a.messageText = "暂时无法自动切换"
      a.informativeText = "配置文件缺失、已有自定义服务或配置已被改动。为保护现有设置，启动器不会覆盖它。"
      a.runModal()
      return
    }
    a.messageText = current ? "恢复 Codex 默认传输？" : "强制使用 HTTP 流式传输？"
    a.informativeText =
      (current
        ? "移除启动器添加的服务配置，恢复由 Codex 自动选择协议。"
        : "跳过模型请求的 WebSocket 重试，仍使用 OpenAI 登录和 HTTPS。多轮对话可能变慢，部分功能或历史会话的显示可能受影响。首次启用会在配置文件旁备份原文件。")
      + "\n\n修改 ~/.codex/config.toml，影响使用该配置的桌面端和 CLI，退出启动器后仍生效。请先结束任务并退出 ChatGPT。重新启动后用新会话验证。"
    if running != nil {
      a.addButton(withTitle: "知道了")
      a.informativeText += "\n\nChatGPT 正在运行，请退出后再来切换。"
      a.runModal()
      return
    }
    a.addButton(withTitle: current ? "恢复自动" : "启用 HTTP")
    a.addButton(withTitle: "取消")
    guard a.runModal() == .alertFirstButtonReturn, running == nil else { return }
    do {
      try HTTPMode.apply(!current)
      httpMode = HTTPMode.status()
      notice = ""
    } catch { NSAlert(error: error).runModal() }
  }
  func launch() {
    if let a = running {
      a.activate(options: [])
      return
    }
    guard ready == true else { return }
    let n = port
    let c = NSWorkspace.OpenConfiguration()
    c.environment = environment(n)
    NSWorkspace.shared.openApplication(
      at: URL(fileURLWithPath: "/Applications/ChatGPT.app"), configuration: c
    ) { a, _ in
      DispatchQueue.main.async { [self] in
        launched = a?.processIdentifier ?? 0
        used = n
        notice = a == nil ? "启动失败，请检查 ChatGPT 安装位置。" : ""
        refresh()
      }
    }
  }
}
struct SettingsPanel: View {
  @ObservedObject var m: Model
  @Environment(\.dismiss) var dismiss
  @State var text: String
  @State var result = ""
  @AppStorage("autoUpdateCheck") var autoCheck=true
  var body: some View {
    VStack(alignment: .leading, spacing: 17) {
      HStack{Text("代理与数据").font(.title2.bold());Spacer();Text("v"+Updates.version)}
      Toggle("启动时检查更新（立即生效）",isOn:$autoCheck)
      Text("本机 HTTP / 混合代理").font(.headline)
      HStack {
        Text("127.0.0.1 :").monospaced()
        TextField("端口", text: $text).frame(width: 88).onChange(of: text) { result = "" }
        Button("测试端口") { if let n = validPort(text) { result = probe(n) ? "端口可连接" : "端口未响应" } }
          .disabled(validPort(text) == nil)
        Spacer()
        Button("恢复默认") { text = "7890" }
      }
      Text(
        validPort(text) == nil
          ? "请输入 1 至 65535 的端口号。"
          : result.isEmpty ? "请与 FlClash 的混合端口保持一致。端口测试仅检查本机 TCP 连接。" : result
      ).foregroundStyle(.secondary)
      Text("保存后，下次从面板启动 ChatGPT 时生效。不会修改 FlClash、系统代理或正在运行的进程。").fixedSize(
        horizontal: false, vertical: true)
      Divider()
      Text("记录如何保留").font(.headline)
      Text(
        "只读本机 Codex 日志和会话标题索引。内存中最多保留近 72 小时的 12,000 条协议事件，退出即释放。重开后从现有日志重新读取。原始日志的清理由 Codex 管理。"
      ).fixedSize(horizontal: false, vertical: true)
      Text("端口、更新偏好和查看时段存入本机偏好设置。启动器不另存聊天内容，也不上传记录。").foregroundStyle(.secondary).fixedSize(
        horizontal: false, vertical: true)
      HStack {
        Spacer()
        Button("取消") { dismiss() }.keyboardShortcut(.cancelAction)
        Button("保存设置") {
          if let p = validPort(text) {
            m.port = p
            m.ready = nil
            m.notice = ""
            UserDefaults.standard.set(p, forKey: "proxyPort")
            m.refresh()
            dismiss()
          }
        }.keyboardShortcut(.defaultAction).disabled(validPort(text) == nil)
      }
    }.padding(26).frame(width: 470)
  }
}
struct Dashboard: View {
  @ObservedObject var updates:Updates
  @ObservedObject var m: Model
  @State var settings = false
  @State var history = false
  @State var search = ""
  @State var selection: String?
  var list: [Event] {
    var seen = Set<String>()
    return m.scoped.filter { e in
      if let selection, e.thread != selection { return false }
      if !history && selection == nil
        && ((search.isEmpty && !m.named(e)) || e.thread.isEmpty || !seen.insert(e.thread).inserted)
      {
        return false
      }
      return search.isEmpty || m.title(e).localizedCaseInsensitiveContains(search)
        || e.thread.contains(search)
    }
  }
  var body: some View {
    VStack(spacing: 16) {
      HStack(spacing: 10) {
        Image(systemName: "point.3.connected.trianglepath.dotted").font(.title2.bold())
          .foregroundStyle(blue)
        Text("Codex 连接面板").font(.system(size: 20, weight: .bold))
        Spacer()
        Text("每 3 秒更新  ·  " + df.string(from: m.updated)).font(.caption.monospacedDigit())
          .foregroundStyle(.secondary)
        Button {
          m.refresh()
        } label: {
          Image(systemName: "arrow.clockwise")
        }.help("立即刷新")
        Button(updates.label){updates.check(m.port,manual:true)}.disabled(updates.busy)
        Button {
          settings = true
        } label: {
          Label("设置", systemImage: "gearshape")
        }.keyboardShortcut(",", modifiers: .command)
      }
      hero
      HStack {
        Label("模型传输", systemImage: "arrow.left.arrow.right").fontWeight(.medium)
        Text(m.httpMode == true ? "强制 HTTP" : m.httpMode == false ? "自动" : "配置待检查").foregroundStyle(
          .secondary)
        Spacer()
        Text("影响桌面端与 CLI").font(.caption).foregroundStyle(.secondary)
        Button(m.httpMode == true ? "恢复自动" : "强制 HTTP…") { m.chooseTransport() }
      }
      HStack {
        if selection != nil {
          Button("‹  返回") {
            selection = nil
            search = ""
          }
          Text("会话详情").bold()
        } else {
          Picker("", selection: $history) {
            Text("会话概览").tag(false)
            Text("全部事件").tag(true)
          }.pickerStyle(.segmented).labelsHidden().frame(width: 174)
        }
        Spacer()
        TextField("搜索会话或 ID", text: $search).textFieldStyle(.roundedBorder).frame(width: 170)
        Picker("", selection: $m.range) {
          ForEach(hours, id: \.self) { h in Text("近 \(h) 小时").tag(h) }
        }.labelsHidden().frame(width: 120).onChange(of: m.range) {
          UserDefaults.standard.set(m.range, forKey: "hours")
        }
      }
      table
      HStack {
        Image(systemName: "info.circle")
        Text("WS 请求仅表示发起请求。握手成功也只代表当时连通。")
        Spacer()
        Button("数据说明") { settings = true }.buttonStyle(.link)
      }.foregroundStyle(.secondary).font(.caption)
    }.padding(22).frame(minWidth: 780, minHeight: 600).background(
      Color(nsColor: .windowBackgroundColor)
    )
    .sheet(isPresented: $settings) { SettingsPanel(m: m, text: String(m.port)) }
  }
  var hero: some View {
    let e = list.first
    return VStack(alignment: .leading, spacing: 17) {
      HStack(alignment: .top) {
        VStack(alignment: .leading, spacing: 7) {
          Text(selection != nil ? "该会话最近事件" : history ? "最近事件" : "最近会话事件").foregroundStyle(
            .white.opacity(0.72))
          HStack {
            Circle().fill(
              e?.kind == .ws ? mint : e?.kind == .request ? .cyan : e?.kind.color ?? .gray
            ).frame(width: 11, height: 11)
            Text(m.error ? "日志读取失败" : e?.kind.label ?? "暂无记录").font(
              .system(size: 25, weight: .bold))
          }
          Text(e.map { stamp($0.time) + "   " + m.title($0) } ?? "等待 Codex 发起请求").lineLimit(1)
            .truncationMode(.tail).foregroundStyle(.white.opacity(0.85))
        }.frame(maxWidth: .infinity, alignment: .leading)
        Rectangle().fill(.white.opacity(0.16)).frame(width: 1, height: 75).padding(.horizontal, 16)
        VStack(alignment: .leading, spacing: 8) {
          HStack {
            Text("本机代理")
            Spacer()
            Button("修改端口") { settings = true }.buttonStyle(.plain).foregroundStyle(mint)
          }.foregroundStyle(.white.opacity(0.8))
          Text("127.0.0.1:\(String(m.port))").font(
            .system(size: 20, weight: .semibold, design: .monospaced))
          Label(
            m.ready == true ? "端口可连接" : m.ready == nil ? "检测中" : "端口未响应",
            systemImage: m.ready == true ? "checkmark.circle.fill" : "circle.dashed"
          ).foregroundStyle(m.ready == true ? mint : .orange)
        }.frame(width: 215)
      }
      Rectangle().fill(.white.opacity(0.16)).frame(height: 1)
      HStack {
        Text(m.note).font(.callout).foregroundStyle(.white.opacity(0.88))
        Spacer()
        Button {
          m.launch()
        } label: {
          Label(m.pid == 0 ? "通过代理启动 Codex" : "切换到 Codex", systemImage: "arrow.up.right")
            .fontWeight(.semibold).padding(.horizontal, 14).padding(.vertical, 8).background(
              .white, in: RoundedRectangle(cornerRadius: 9)
            ).foregroundStyle(Color(red: 0.04, green: 0.2, blue: 0.38))
        }.buttonStyle(.plain).disabled(m.pid == 0 && m.ready != true)
      }
    }.foregroundStyle(.white).padding(20).background(
      LinearGradient(
        colors: [
          Color(red: 0.065, green: 0.13, blue: 0.25), Color(red: 0.07, green: 0.25, blue: 0.38),
        ], startPoint: .leading, endPoint: .trailing), in: RoundedRectangle(cornerRadius: 18))
  }
  var table: some View {
    let rows = list
    return VStack(spacing: 0) {
      HStack {
        Text("会话名称")
        Spacer()
        Text("协议事件").frame(width: 150, alignment: .leading)
        Text("记录时间").frame(width: 110, alignment: .trailing)
        Color.clear.frame(width: 16, height: 1)
      }.font(.caption.bold()).foregroundStyle(.secondary).padding(.horizontal, 16).padding(
        .vertical, 10)
      Divider()
      if rows.isEmpty {
        Spacer()
        Text(m.error ? "无法读取 Codex 本地日志" : search.isEmpty ? "此时段没有匹配的会话，可查看全部事件" : "没有找到匹配的会话")
          .foregroundStyle(.secondary)
        Spacer()
      } else {
        ScrollView {
          LazyVStack(spacing: 0) {
            ForEach(rows) { e in
              Button {
                if !e.thread.isEmpty && selection == nil {
                  selection = e.thread
                  search = ""
                }
              } label: {
                HStack {
                  Text(m.title(e)).fontWeight(.medium).lineLimit(1).help(
                    m.title(e) + "  " + e.thread)
                  Spacer()
                  HStack(spacing: 5) {
                    Image(systemName: e.kind.symbol)
                    Text(e.kind.label)
                  }.font(.callout.weight(.medium)).foregroundStyle(e.kind.color).padding(
                    .horizontal, 9
                  ).padding(.vertical, 5).background(e.kind.color.opacity(0.10), in: Capsule())
                    .frame(width: 150, alignment: .leading)
                  Text(stamp(e.time)).monospacedDigit().foregroundStyle(.secondary).frame(
                    width: 110, alignment: .trailing)
                  Image(systemName: "chevron.right").foregroundStyle(.tertiary).frame(width: 16)
                    .opacity(selection == nil && !e.thread.isEmpty ? 1 : 0)
                }.padding(.horizontal, 16).frame(height: 46).contentShape(Rectangle())
              }.buttonStyle(.plain).contextMenu {
                if !e.thread.isEmpty {
                  Button("复制会话 ID") {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(e.thread, forType: .string)
                  }
                }
              }
              Divider().padding(.leading, 16)
            }
          }
        }.id(selection ?? (history ? "history" : "summary"))
      }
    }.frame(maxWidth: .infinity, maxHeight: .infinity).background(
      Color(nsColor: .controlBackgroundColor), in: RoundedRectangle(cornerRadius: 14)
    ).clipShape(RoundedRectangle(cornerRadius: 14))
  }
}
class App: NSObject, NSApplicationDelegate {
  let model = Model()
  let updates=Updates()
  var window: NSWindow!, item: NSStatusItem!
  @objc func show() {
    window.makeKeyAndOrderFront(nil)
    NSApp.activate(ignoringOtherApps: true)
  }
  func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool
  {
    show()
    return false
  }
  func applicationDidFinishLaunching(_ n: Notification) {
    let bar = NSMenu()
    let main = NSMenu()
    let edit = NSMenu()
    let root = bar.addItem(withTitle: "", action: nil, keyEquivalent: "")
    root.submenu = main
    main.addItem(withTitle: "显示连接面板", action: #selector(show), keyEquivalent: "1").target = self
    main.addItem(
      withTitle: "关闭窗口", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
    main.addItem(
      withTitle: "退出启动器", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
    bar.addItem(withTitle: "编辑", action: nil, keyEquivalent: "").submenu = edit
    edit.title = "编辑"
    for (name, act, key) in [
      ("复制", "copy:", "c"), ("粘贴", "paste:", "v"), ("剪切", "cut:", "x"), ("全选", "selectAll:", "a"),
    ] { edit.addItem(withTitle: name, action: NSSelectorFromString(act), keyEquivalent: key) }
    NSApp.mainMenu = bar
    window = NSWindow(
      contentRect: NSRect(x: 0, y: 0, width: 860, height: 690),
      styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false
    )
    window.title = "Codex 代理启动器"
    window.isReleasedWhenClosed = false
    window.contentView = NSHostingView(rootView: Dashboard(updates:updates,m: model))
    window.setContentSize(NSSize(width: 860, height: 690))
    window.center()
    item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
    item.button?.target = self
    item.button?.action = #selector(show)
    item.button?.toolTip = "最近会话事件 · 点击显示连接面板"
    show()
    UpdateFiles.acknowledge()
    if !CommandLine.arguments.contains("--updated") && UserDefaults.standard.object(forKey:"autoUpdateCheck") as? Bool != false {updates.check(model.port,manual:false)}
    model.refresh()
    tick()
    Timer.scheduledTimer(withTimeInterval: 3, repeats: true) { [self] _ in tick() }
  }
  func tick() {
    model.refresh()
    let e = model.scoped.first { model.named($0) }
    var title = "CX ·"
    if let e, Date().timeIntervalSince(e.time) < 60 {
      title =
        "CX " + (["", "WS ✓", "HTTP", "失败", "HTTP", "连接中", "WS 请求", "HTTP 请求"][e.kind.rawValue])
    }
    item.button?.title = model.error ? "CX ?" : title
  }
}
if CommandLine.arguments.contains("--check") {
  let r = Reader()
  let (a, t) = try r.load()
  precondition(
    validPort("0") == nil && validPort("65536") == nil && validPort("8888") == 8888
      && environment(8888)["HTTPS_PROXY"] == "http://127.0.0.1:8888")
  let b = try r.load().0
  print(
    a.count, Set(b.map { $0.id }).count == b.count, a.filter { t[$0.thread] != nil }.count,
    a.first?.kind.label ?? "-")
  exit(0)
}
if CommandLine.arguments.contains("--test-transport") {
  let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
  try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
  defer { try? FileManager.default.removeItem(at: dir) }
  let file = dir.appendingPathComponent("config.toml")
  let sample = "model = \"test\"\n[features]\n"
  try sample.write(to: file, atomically: true, encoding: .utf8)
  try HTTPMode.apply(true, to: file)
  precondition(HTTPMode.status(file) == true)
  try HTTPMode.apply(false, to: file)
  let restored = try String(contentsOf: file, encoding: .utf8)
  precondition(restored == sample && HTTPMode.state("model_provider = 'other'") == nil)
  print("HTTP switch and restore OK")
  exit(0)
}
if CommandLine.arguments.contains("--test-update"){
  Task {do{try await UpdateFiles.test();exit(0)}catch{print(error);exit(1)}}
  dispatchMain()
}
if let legacy = UserDefaults.standard.persistentDomain(forName: "local.south.CodexProxyMenu") {
  for k in ["proxyPort","hours"] where UserDefaults.standard.object(forKey:k)==nil {
    if let n=legacy[k] as? Int {UserDefaults.standard.set(n,forKey:k)}
  }
}
let app = NSApplication.shared
let delegate = App()
app.delegate = delegate
app.run()
