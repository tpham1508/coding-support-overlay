import { spawnSync } from 'node:child_process'
import { mkdirSync, statSync, existsSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import path from 'node:path'

const root = fileURLToPath(new URL('../', import.meta.url))

if (process.platform === 'win32') {
  // WASAPI loopback helper, compiled with the csc.exe bundled in .NET Framework 4.x.
  const source = path.join(root, 'resources/system-audio-capture-win.cs')
  const binary = path.join(root, 'bin/system-audio-capture.exe')
  mkdirSync(path.dirname(binary), { recursive: true })
  const script = fileURLToPath(import.meta.url)
  if (existsSync(binary) && statSync(binary).mtimeMs >= Math.max(statSync(source).mtimeMs, statSync(script).mtimeMs)) {
    console.log('System audio helper is up to date.')
    process.exit(0)
  }
  const windir = process.env.WINDIR || 'C:\\Windows'
  const csc = ['Framework64', 'Framework']
    .map((dir) => path.join(windir, 'Microsoft.NET', dir, 'v4.0.30319', 'csc.exe'))
    .find((file) => existsSync(file))
  if (!csc) {
    console.error('csc.exe not found. Enable ".NET Framework 4.8" in Windows Features and retry npm run build:audio.')
    process.exit(1)
  }
  const result = spawnSync(csc, ['/nologo', '/optimize+', '/target:exe', `/out:${binary}`, source], { stdio: 'inherit' })
  if (result.error) console.error(result.error.message)
  if (result.status !== 0) process.exit(1)
  console.log('Built Windows system audio helper.')
  process.exit(0)
}

if (process.platform !== 'darwin') {
  console.log('System audio helper: macOS/Windows only; skipped on this platform.')
  process.exit(0)
}
const source = path.join(root, 'resources/system-audio-capture.swift')
const binary = path.join(root, 'bin/system-audio-capture')
mkdirSync(path.dirname(binary), { recursive: true })
const script = fileURLToPath(import.meta.url)
if (existsSync(binary) && statSync(binary).mtimeMs >= Math.max(statSync(source).mtimeMs, statSync(script).mtimeMs)) {
  console.log('System audio helper is up to date.')
  process.exit(0)
}
const result = spawnSync('xcrun', [
  'swiftc', '-swift-version', '5', '-O',
  '-target', `${process.arch === 'arm64' ? 'arm64' : 'x86_64'}-apple-macos13.0`,
  source, '-o', binary,
  '-framework', 'ScreenCaptureKit', '-framework', 'CoreMedia', '-framework', 'AudioToolbox'
], { stdio: 'inherit' })
if (result.error) console.error(result.error.message)
if (result.status !== 0) {
  console.error('Install Xcode Command Line Tools (xcode-select --install) and retry npm run build:audio.')
  process.exit(1)
}
console.log('Built macOS system audio helper.')
