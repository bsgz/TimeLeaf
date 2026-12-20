from PIL import Image, ImageDraw, ImageFilter
from math import sin,exp
import random
random.seed(12)
w,h=1800,1200
im=Image.new('RGB',(w,h));d=ImageDraw.Draw(im)
for y in range(h):
 f=min(1,y/720);d.line((0,y,w,y),fill=tuple(round(a*(1-f)+b*f) for a,b in zip((135,195,196),(255,233,190))))
sun=Image.new('RGBA',im.size);s=ImageDraw.Draw(sun);s.ellipse((1300,126,1492,318),fill='#fff7d9');im.paste(sun,(0,0),sun)
for i,c in enumerate(['#acd1c5','#88bcb3','#619f97','#428980','#20675e','#164e48']):
 pts=[];noise=0
 for x in range(w):
  noise=noise*.975+random.uniform(-2,2); y=395+i*132+100*sin(x/326+i*4)+50*sin(x/154+i)+19*sin(x/63+i)+noise
  pts.append((x,y))
 d.polygon([(0,h),*pts,(w,h)],fill=c)
 im=im.filter(ImageFilter.GaussianBlur(1));d=ImageDraw.Draw(im)
im.save('Hills.jpg',quality=91)