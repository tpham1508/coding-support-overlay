// npm runs `node-gyp rebuild` by default when binding.gyp exists. The addon
// (hide_capture.mm) is macOS-only, so skip it elsewhere instead of failing install.
import { spawnSync } from 'node:child_process'

if (process.platform !== 'darwin') {
  console.log('Native macOS addon: skipped on this platform.')
  process.exit(0)
}
const gyp = process.env.npm_config_node_gyp
const result = gyp
  ? spawnSync(process.execPath, [gyp, 'rebuild'], { stdio: 'inherit' })
  : spawnSync('npx', ['--yes', 'node-gyp', 'rebuild'], { stdio: 'inherit' })
process.exit(result.status ?? 1)
