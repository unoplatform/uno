"""video.py <out.mp4> <label=file[@WxH]> ... [--crop WxH] [--seconds N]: puts recordings side by side with a header. @WxH scales that file first."""
import subprocess, sys, json
args = sys.argv[1:]; seconds = None
if '--seconds' in args: i = args.index('--seconds'); seconds = args[i + 1]; del args[i:i + 2]
crop = None
if '--crop' in args: i = args.index('--crop'); crop = args[i + 1]; del args[i:i + 2]
out, pairs = args[0], [a.split('=', 1) for a in args[1:]]
fit = [f.rsplit('@', 1)[1].split('x') if '@' in f else None for _, f in pairs]; pairs = [(l, f.rsplit('@', 1)[0]) for l, f in pairs]
def size(f):
    s = json.loads(subprocess.check_output(['ffprobe', '-v', 'error', '-select_streams', 'v', '-show_entries', 'stream=width,height', '-of', 'json', f]))['streams'][0]; return s['width'], s['height']
sizes = [tuple(map(int, t)) if t else size(f) for (_, f), t in zip(pairs, fit)]; W, H = min(s[0] for s in sizes), min(s[1] for s in sizes)
if crop: W, H = map(int, crop.split('x'))
W -= W % 2; H -= H % 2; top, gap = 52, 12
font = 'C\\:/Windows/Fonts/segoeuib.ttf' if sys.platform == 'win32' else '/System/Library/Fonts/Helvetica.ttc'
g = ''
for i, (label, f) in enumerate(pairs):
    g += f"[{i}:v]{'scale=' + ':'.join(fit[i]) + ':flags=lanczos,' if fit[i] else ''}crop={W}:{H}:0:0,pad={W + (gap if i + 1 < len(pairs) else 0)}:{H + top}:0:{top}:white,drawtext=fontfile='{font}':text='{label}':fontsize=26:fontcolor=black:x=({W}-tw)/2:y=14[v{i}];"
g += ''.join(f'[v{i}]' for i in range(len(pairs))) + (f'hstack=inputs={len(pairs)}:shortest=1,' if len(pairs) > 1 else '') + 'format=yuv420p[o]'
cmd = ['ffmpeg', '-y', '-loglevel', 'error'] + sum((['-i', f] for _, f in pairs), []) + ['-filter_complex', g, '-map', '[o]', '-an', '-c:v', 'libx264', '-preset', 'slow', '-crf', '20', '-movflags', '+faststart', '-map_metadata', '-1'] + (['-t', seconds] if seconds else []) + [out]
subprocess.run(cmd, check=True); print(out, size(out))
