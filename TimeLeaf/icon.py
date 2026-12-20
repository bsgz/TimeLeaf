from PIL import Image,ImageDraw
im=Image.new('RGBA',(512,512)); d=ImageDraw.Draw(im)
d.rounded_rectangle((0,0,511,511),136,'#116657')
d.arc((86,86,426,426),-20,273,'#effdf6',39)
d.line((251,175,251,260,319,303),'#effdf6',36,joint='curve')
d.ellipse((233,156,269,192),'#effdf6');d.ellipse((300,284,336,320),'#effdf6')
d.ellipse((325,76,417,168),'#c0f487')
im.save('leaf.ico',sizes=[(i,i) for i in (16,24,32,48,64,128,256)])