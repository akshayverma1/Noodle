const path = require('node:path');
const sharp = require('sharp');

const titles = [
  'Charlotte-inspired turbine', 'Freehand', 'Connect',
  'Parallel', 'Split & merge', 'Ramps',
  'Best-fit loop', 'Move', 'Smooth'
];
const width = 1984, margin = 48, gap = 32, frameW = 608, frameH = 342;
const header = 160, rowPitch = 426, height = header + rowPitch * 3 + 8;
const ink = '#072F29', cream = '#FFF4DB', gold = '#FFC529';
const file = name => path.resolve(__dirname, name);
const label = (x, y, text, size, weight = 500, color = cream, anchor = 'start') =>
  `<text x="${x}" y="${y}" font-size="${size}" font-weight="${weight}" fill="${color}" text-anchor="${anchor}">${text.replaceAll('&', '&amp;')}</text>`;

async function render() {
  const mark = await sharp(file('wordmark.svg'))
    .resize(204).png().toBuffer();
  let type = [
    label(280, 86, 'Road & Rail Tools', 32, 600),
    label(width-margin, 64, 'Shot studies', 36, 600, cream, 'end'),
    label(width-margin, 98, 'Previsualisation · Illustrative UI', 22, 400, '#B6CEC2', 'end'),
    `<path d="M48 130 H1936" stroke="${cream}" stroke-opacity=".25"/>`
  ].join('');
  const layers = [{input:mark, left:margin, top:36}];
  for (const [i,title] of titles.entries()) {
    const number = String(i+1).padStart(2,'0');
    const left = margin + (i%3)*(frameW+gap);
    const top = header + Math.floor(i/3)*rowPitch;
    const input = await sharp(file(`out/${number}.png`))
      .resize(frameW,frameH,{fit:'contain',background:ink}).png().toBuffer();
    layers.push({input, left, top});
    const baseline = top + frameH + 41;
    type += label(left,baseline-1,number,23,600,gold) + label(left+49,baseline,title,29,600);
  }
  layers.push({input:Buffer.from(`<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}"><g font-family="Helvetica Neue, Arial, sans-serif">${type}</g></svg>`),left:0,top:0});
  await sharp({create:{width,height,channels:3,background:ink}})
    .composite(layers).png().toFile(file('out/Noodle-Shot-Studies.png'));
}
render().catch(error => { console.error(error); process.exitCode = 1; });
