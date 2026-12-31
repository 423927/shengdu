const fs=require('fs'),path=require('path'),{Resvg}=require('@resvg/resvg-js');
const root=path.resolve(__dirname,'..');
const res=path.join(root,'android','res','drawable-nodpi');
fs.mkdirSync(res,{recursive:true});
function paint(file,width) {
 let src=fs.readFileSync(path.join(__dirname,file+'.svg'));
 return new Resvg(src,{fitTo:{mode:'width',value:width}}).render().asPng();
}
fs.writeFileSync(path.join(res,'devices.png'),paint('devices',1080));
fs.writeFileSync(path.join(res,'brand.png'),paint('brand',216));
let sizes=[16,20,24,32,40,48,64,128,256], chunks=sizes.map(n=>paint('brand',n));
let header=Buffer.alloc(6+16*sizes.length);header.writeUInt16LE(1,2);header.writeUInt16LE(sizes.length,4);
let cursor=header.length;
sizes.forEach((n,i)=>{
 let j=6+i*16;header[j]=n%256;header[j+1]=n%256;header.writeUInt16LE(1,j+4);header.writeUInt16LE(32,j+6);
 header.writeUInt32LE(chunks[i].length,j+8);header.writeUInt32LE(cursor,j+12);cursor+=chunks[i].length;
});
fs.writeFileSync(path.join(root,'pc','brand.ico'),Buffer.concat([header,...chunks]));
