// Optional only. Regenerate the prebuilt Windows icon with Node and sharp.
const fs = require('node:fs')
const path = require('node:path')
const sharp = require('sharp')
const root = path.resolve(__dirname, '../assets')
const sizes = [16,20,24,28,32,40,48,64,96,128,256]
async function generate(){
  const svg = fs.readFileSync(path.join(root, 'SoundScout.svg'),'utf8')
  const icons = await Promise.all(sizes.map(size=>{
    const small = svg.replace('stroke-width="24"','stroke-width="30"').replace('r="151"','r="161"')
    return sharp(Buffer.from(size<=24?small:svg), {density:192}).resize(size,size).png().toBuffer()
  }))
  const header = Buffer.alloc(6+16*sizes.length)
  header.writeUInt16LE(1,2)
  header.writeUInt16LE(sizes.length,4)
  let offset=header.length
  icons.forEach((icon,i)=>{
    const start=6+i*16
    header[start]=header[start+1]=sizes[i] % 256
    header.writeUInt16LE(1,start+4)
    header.writeUInt16LE(32,start+6)
    header.writeUInt32LE(icon.length,start+8)
    header.writeUInt32LE(offset,start+12)
    offset+=icon.length
  })
  fs.writeFileSync(path.join(root,'SoundScout.ico'),Buffer.concat([header,...icons]))
  fs.writeFileSync(path.join(root,'SoundScout.png'),icons.at(-1))
}
generate().catch(error=>{console.error(error);process.exitCode=1})
