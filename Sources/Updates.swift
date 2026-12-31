import AppKit
import CryptoKit
import SwiftUI

struct UpdateAsset: Codable {
  let name: String
  let size: Int
  let sha256: String
}
struct UpdateFeed: Codable {
  let version: String
  let mac: UpdateAsset
}
struct UpdateIssue: LocalizedError {
  let errorDescription: String?
  init(_ message: String) { errorDescription = message }
}
enum UpdateFiles {
  static let fm = FileManager.default
  static func verify(_ data: Data, _ signature: Data, _ pem: String) throws -> UpdateFeed {
    let key = try P256.Signing.PublicKey(pemRepresentation: pem)
    let sig = try P256.Signing.ECDSASignature(derRepresentation: signature)
    guard key.isValidSignature(sig, for: data) else { throw UpdateIssue("更新签名不匹配。") }
    let feed = try JSONDecoder().decode(UpdateFeed.self, from: data)
    guard feed.version.range(of: #"^\d+\.\d+(\.\d+)?$"#,options:.regularExpression) != nil,
          feed.mac.name == "Codex-Proxy-Launcher-\(feed.version)-arm64.zip" else {
      throw UpdateIssue("更新清单与本机平台不匹配。")
    }
    return feed
  }
  static func digest(_ bytes: Data) -> String {
    SHA256.hash(data: bytes).map { String(format:"%02x",$0) }.joined()
  }
  static func verifyPackage(_ data: Data, _ asset: UpdateAsset) throws {
    guard data.count == asset.size, digest(data) == asset.sha256 else {
      throw UpdateIssue("完整包校验失败，未安装。")
    }
  }
  static func swap(_ a: URL, _ b: URL) throws {
    guard renamex_np(a.path,b.path,UInt32(RENAME_SWAP)) == 0 else {
      throw UpdateIssue("无法交换应用文件。请将启动器安装到可写的本机应用程序目录。")
    }
  }
  static func replace(_ live: URL,_ candidate: URL, run: () async throws -> Void) async throws {
    try swap(live,candidate)
    do { try await run() } catch {
      try swap(live,candidate)
      throw error
    }
  }
  static func tool(_ exe:String, _ args:[String]) throws {
    let p=Process()
    p.executableURL=URL(fileURLWithPath:exe)
    p.arguments=args
    try p.run()
    p.waitUntilExit()
    if p.terminationStatus != 0 { throw UpdateIssue("无法验证新版应用，更新已停止。") }
  }
  static func preflight(_ dir: URL,_ version:String) throws {
    let plist=dir.appendingPathComponent("Contents/Info.plist")
    let info=try PropertyListSerialization.propertyList(from: Data(contentsOf:plist),format:nil) as? [String:Any]
    guard info?["CFBundleIdentifier"] as? String == Bundle.main.bundleIdentifier,
          info?["CFBundleShortVersionString"] as? String == version else {
      throw UpdateIssue("应用标识或版本号与更新清单不一致。")
    }
    try tool("/usr/bin/codesign",["--verify","--deep","--strict",dir.path])
  }
  static func marker(_ id:String) -> URL { fm.temporaryDirectory.appendingPathComponent("codex-ready-"+id) }
  static func acknowledge(){
    let args=CommandLine.arguments
    if args.count==3,args[1]=="--updated",let id=UUID(uuidString:args[2]) {
      try? Data("ready".utf8).write(to:marker(id.uuidString),options:.withoutOverwriting)
    }
  }
  @MainActor static func restart(_ live:URL) async throws {
    let id=UUID().uuidString
    let ready=marker(id)
    defer{try? fm.removeItem(at:ready)}
    let options=NSWorkspace.OpenConfiguration()
    options.createsNewApplicationInstance=true
    options.arguments=["--updated",id]
    let child=try await NSWorkspace.shared.openApplication(at:live,configuration:options)
    guard child.processIdentifier != getpid() else {throw UpdateIssue("无法启动新版实例。")}
    for _ in 0..<150 {
      if child.isTerminated {break}
      if fm.fileExists(atPath:ready.path){return}
      try await Task.sleep(nanoseconds:200_000_000)
    }
    if !child.isTerminated {_=child.terminate()}
    throw UpdateIssue("新版启动失败，已恢复旧版。")
  }
  static func test() async throws {
    let dir=fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    try fm.createDirectory(at:dir,withIntermediateDirectories:true)
    defer{try? fm.removeItem(at:dir)}
    let old=dir.appendingPathComponent("old"),new=dir.appendingPathComponent("new")
    let user=dir.appendingPathComponent("settings.json")
    try Data([3]).write(to:user); try Data([1]).write(to:old);try Data([2]).write(to:new)
    let key=P256.Signing.PrivateKey()
    let asset=UpdateAsset(name:"Codex-Proxy-Launcher-4.3-arm64.zip",size:1,sha256:digest(Data([2])))
    let bytes=try JSONEncoder().encode(UpdateFeed(version:"4.3",mac:asset))
    let sig=try key.signature(for:bytes).derRepresentation
    _=try verify(bytes,sig,key.publicKey.pemRepresentation)
    precondition((try? verify(bytes+Data([0]),sig,key.publicKey.pemRepresentation)) == nil)
    try verifyPackage(Data([2]),asset)
    precondition((try? verifyPackage(Data([1]),asset)) == nil)
    do{try await replace(old,new){throw UpdateIssue("模拟启动失败")}}catch is UpdateIssue{}
    let restored=try Data(contentsOf:old)
    try await replace(old,new){}
    let installed=try Data(contentsOf:old), saved=try Data(contentsOf:user)
    precondition(restored==Data([1]) && installed==Data([2]) && saved==Data([3]))
    print("Update signature, checksum, rollback, data preservation OK")
  }
}

final class Updates: ObservableObject {
  @Published var busy=false
  @Published var label="检查更新"
  static let version=Bundle.main.object(forInfoDictionaryKey:"CFBundleShortVersionString") as? String ?? "4.2.1"
  @MainActor func check(_ port:Int,manual:Bool){
    guard !busy else{return}
    busy=true; label="检查中…"
    Task {
      var report=manual
      defer{busy=false;label="检查更新"}
      do {
        let config=URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest=30
        if await Task.detached(operation:{probe(port)}).value {
          config.connectionProxyDictionary=["HTTPEnable":1,"HTTPProxy":"127.0.0.1","HTTPPort":port,
              "HTTPSEnable":1,"HTTPSProxy":"127.0.0.1","HTTPSPort":port]
        }
        let session=URLSession(configuration:config)
        defer{session.invalidateAndCancel()}
        func get(_ path:String)async throws -> Data{
          let url=URL(string:"https://github.com/st-open/codex-proxy-launcher/releases/"+path)!
          let (bytes,response)=try await session.data(from:url)
          guard (response as? HTTPURLResponse)?.statusCode == 200 else {throw UpdateIssue("GitHub 暂时无法提供更新。")}
          return bytes
        }
        guard let url=Bundle.main.url(forResource:"update-public",withExtension:"pem") else{throw UpdateIssue("缺少更新公钥。")}
        let feed=try await UpdateFiles.verify(get("latest/download/update.json"),get("latest/download/update.sig"),String(contentsOf:url,encoding:.utf8))
        guard feed.version.compare(Self.version,options:.numeric) == .orderedDescending else{
          if manual {let a=NSAlert();a.messageText="已是最新版本 v"+Self.version;a.runModal()}
          return
        }
        let prompt=NSAlert()
        prompt.messageText="更新到 v"+feed.version+"？"
        prompt.informativeText="将下载完整应用，校验后重启启动器。个人设置与 Codex 数据保持不变。"
        prompt.addButton(withTitle:"立即更新"); prompt.addButton(withTitle:"稍后")
        guard prompt.runModal() == .alertFirstButtonReturn else{return}
        report=true;label="正在下载…"
        let data=try await get("download/v"+feed.version+"/"+feed.mac.name)
        try UpdateFiles.verifyPackage(data,feed.mac)
        let live=Bundle.main.bundleURL
        let parent=live.deletingLastPathComponent()
        guard live.pathExtension=="app", !live.path.hasPrefix("/Volumes/"),UpdateFiles.fm.isWritableFile(atPath:parent.path) else {
          throw UpdateIssue("请将应用复制到可写的应用程序目录再更新。")
        }
        let stage=parent.appendingPathComponent(".codex-update-"+UUID().uuidString)
        try UpdateFiles.fm.createDirectory(at:stage,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700])
        var cleanup=true
        defer{if cleanup{try? UpdateFiles.fm.removeItem(at:stage)}}
        let zip=stage.appendingPathComponent("release.zip")
        try data.write(to:zip)
        let app=stage.appendingPathComponent("Codex 代理启动器.app")
        label="验证新版…"
        try UpdateFiles.tool("/usr/bin/ditto",["-x","-k",zip.path,stage.path])
        try UpdateFiles.preflight(app,feed.version)
        cleanup=false
        try await UpdateFiles.replace(live,app){try await UpdateFiles.restart(live)}
        try? UpdateFiles.fm.removeItem(at:stage)
        NSApp.terminate(nil)
      }catch{
        if report{let a=NSAlert(error:error);a.runModal()}
      }
    }
  }
}
