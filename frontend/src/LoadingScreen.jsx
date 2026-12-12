import { motion, useReducedMotion } from 'motion/react'
import './LoadingScreen.css'

const flowers = [
  { x: 78, y: 178, size: 17, color: 'rose', delay: 0.85, rotation: -16 },
  { x: 103, y: 103, size: 12, color: 'ivory', delay: 1.05, rotation: 12 },
  { x: 135, y: 66, size: 8, color: 'rose', delay: 1.25, rotation: 30 },
  { x: 61, y: 233, size: 9, color: 'ivory', delay: 1.3, rotation: -12 },
  { x: 324, y: 169, size: 16, color: 'ivory', delay: 0.95, rotation: 18 },
  { x: 299, y: 99, size: 12, color: 'rose', delay: 1.15, rotation: -16 },
  { x: 265, y: 66, size: 8, color: 'ivory', delay: 1.35, rotation: 22 },
  { x: 339, y: 232, size: 9, color: 'rose', delay: 1.2, rotation: 8 },
]

const branches = [
  'M197 350 C147 344 91 315 76 264 C57 199 73 124 128 72',
  'M151 337 C111 309 69 291 58 237',
  'M111 302 C71 268 56 220 77 178',
  'M74 223 C75 172 78 133 104 103',
  'M203 350 C253 344 309 315 324 264 C343 199 327 124 272 72',
  'M249 337 C289 309 331 291 342 237',
  'M289 302 C329 268 344 220 323 169',
  'M326 223 C325 172 322 133 298 99',
]

const leaves = [
  'M124 318 C91 308 92 283 94 277 C112 282 126 296 124 318Z',
  'M110 304 C116 278 132 271 143 273 C140 291 128 303 110 304Z',
  'M80 264 C56 254 51 239 52 224 C70 231 80 247 80 264Z',
  'M77 236 C83 213 97 207 108 207 C104 222 92 232 77 236Z',
  'M72 189 C52 177 53 159 57 147 C71 156 77 172 72 189Z',
  'M79 157 C85 136 100 131 110 132 C104 147 94 155 79 157Z',
  'M89 126 C83 104 93 91 104 85 C107 102 101 116 89 126Z',
  'M119 93 C121 75 132 65 145 64 C142 78 133 88 119 93Z',
]

const petals = [
  { left: '10%', top: '24%', delay: 0.2, duration: 6.8, rotation: -30, color: 'pink' },
  { left: '84%', top: '18%', delay: 1.4, duration: 7.4, rotation: 40, color: 'cream' },
  { left: '16%', top: '69%', delay: 2.2, duration: 8.2, rotation: 25, color: 'cream' },
  { left: '79%', top: '72%', delay: 0.8, duration: 7.1, rotation: -25, color: 'pink' },
  { left: '7%', top: '48%', delay: 1.8, duration: 8.6, rotation: 50, color: 'pink' },
  { left: '92%', top: '48%', delay: 2.7, duration: 7.8, rotation: -40, color: 'cream' },
]

function Blossom({ x, y, size, color, delay, rotation, reduced }) {
  return <g transform={`translate(${x} ${y}) rotate(${rotation})`}>
    <motion.g
      initial={reduced ? false : { opacity: 0, scale: 0.35, rotate: -35 }}
      animate={{ opacity: 1, scale: 1, rotate: 0 }}
      transition={{ delay: reduced ? 0 : delay, duration: reduced ? 0 : 0.8, type: 'spring', bounce: 0.28 }}
      className={`bloom bloom-${color}`}
    >
      {[0, 72, 144, 216, 288].map(angle => <ellipse key={angle} cx="0" cy={-size * 0.47} rx={size * 0.34} ry={size * 0.59} transform={`rotate(${angle})`}/>)}
      <circle className="bloom-center" r={size * 0.16}/>
    </motion.g>
  </g>
}

function BotanicalWreath({ reduced }) {
  return <svg className="botanical-wreath" viewBox="0 0 400 400" aria-hidden="true">
    <g className="botanical-stems" fill="none" strokeLinecap="round" strokeLinejoin="round">
      {branches.map((path, i) => <motion.path key={path} d={path}
        initial={reduced ? false : { pathLength: 0, opacity: 0 }}
        animate={{ pathLength: 1, opacity: 1 }}
        transition={{ pathLength: { duration: 1.7, delay: i * 0.07, ease: 'easeInOut' }, opacity: { duration: 0.3 } }}/>) }
    </g>
    {[false, true].map(mirror => <g key={String(mirror)} transform={mirror ? 'translate(400 0) scale(-1 1)' : undefined}>
      {leaves.map((path, i) => <motion.path key={path} d={path} className="botanical-leaf"
        initial={reduced ? false : { opacity: 0, scale: 0.6 }}
        animate={{ opacity: 1, scale: 1 }}
        transition={{ delay: reduced ? 0 : 0.45 + i * 0.075, duration: reduced ? 0 : 0.7, ease: 'easeOut' }}/>) }
    </g>)}
    {flowers.map(flower => <Blossom key={`${flower.x}-${flower.y}`} {...flower} reduced={reduced}/>)}
    <motion.path d="M188 350 Q200 354 212 350" className="botanical-tie" fill="none"
      initial={reduced ? false : { opacity: 0 }} animate={{ opacity: 1 }} transition={{ delay: reduced ? 0 : 1.4, duration: 0.5 }}/>
  </svg>
}

export default function LoadingScreen() {
  const reduced = useReducedMotion()
  return <motion.div className="flower-splash" role="status" aria-live="polite" aria-label="Загружаем Maison Flowers"
    initial={{ opacity: 1 }} exit={{ opacity: 0 }} transition={{ duration: reduced ? 0.15 : 0.55, ease: 'easeInOut' }}>
    <div className="flower-splash-grain" aria-hidden="true"/>
    <div className="flower-splash-petals" aria-hidden="true">
      {petals.map((petal, i) => <motion.span key={i} className={`falling-petal falling-petal-${petal.color}`} style={{ left: petal.left, top: petal.top }}
        initial={reduced ? { opacity: 0 } : { opacity: 0, y: -15, rotate: petal.rotation }}
        animate={reduced ? { opacity: 0 } : { opacity: [0, 0.6, 0.45, 0], y: [-15, 10, 35, 60], x: [0, 10, -4, 12], rotate: [petal.rotation, petal.rotation + 45, petal.rotation + 100, petal.rotation + 150] }}
        transition={{ delay: petal.delay, duration: petal.duration, repeat: Infinity, ease: 'easeInOut' }}/>) }
    </div>
    <div className="flower-splash-content">
      <div className="flower-splash-emblem">
        <motion.div className="flower-splash-halo" initial={reduced ? false : { opacity: 0, scale: 0.85 }} animate={{ opacity: 1, scale: 1 }} transition={{ duration: 1.6, ease: 'easeOut' }}/>
        <BotanicalWreath reduced={reduced}/>
        <motion.img className="flower-splash-logo" src="/maison-logo.png" alt=""
          initial={reduced ? false : { opacity: 0, scale: 0.94, y: 8 }} animate={{ opacity: 1, scale: 1, y: 0 }}
          transition={{ delay: reduced ? 0 : 0.35, duration: reduced ? 0 : 1.1, ease: 'easeOut' }}/>
      </div>
      <motion.div className="flower-splash-caption" initial={reduced ? false : { opacity: 0, y: 8 }} animate={{ opacity: 1, y: 0 }} transition={{ delay: reduced ? 0 : 1.3, duration: 0.7 }}>
        <span className="flower-splash-label">ВАША ЦВЕТОЧНАЯ МАСТЕРСКАЯ</span>
        <span className="flower-splash-message">Готовим всё для вас <span className="flower-loading-dots" aria-hidden="true"><i/><i/><i/></span></span>
      </motion.div>
    </div>
  </motion.div>
}
