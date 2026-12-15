# SPDX-License-Identifier: GPL-3.0-or-later
"""Regenerate GMPDT's original decorative workspace art (requires Pillow)."""
from pathlib import Path
from math import exp, sin
from random import Random
from PIL import Image, ImageDraw, ImageFilter

out = Path(__file__).resolve().parents[1] / 'src/Gmpdt.Desktop/Assets/Themes'
out.mkdir(exist_ok=True)
w, h = 512, 320
rng = Random(2007)
sky = Image.new('RGB', (w, h))
for y in range(h):
    for x in range(w):
        xx, yy = x / w, y / h
        center = exp(-((xx - .25) ** 2 * 7 + (yy - .43) ** 2 * 4))
        horizon = exp(-((yy - .72) * 7) ** 2)
        pale = min(1, center * .76 + horizon * .22)
        sky.putpixel((x, y), (int(10 + pale * 156), int(103 + pale * 121), int(199 + pale * 52)))
clouds = Image.new('RGBA', sky.size)
c = ImageDraw.Draw(clouds)
for _ in range(44):
    x, y = rng.randint(-35, w+15), rng.randint(200, 258)
    a, b = rng.randint(14, 67), rng.randint(4, 18)
    c.ellipse((x-a, y-b, x+a, y+b), fill=(244, 255, 255, rng.randint(19, 94)))
sky = Image.alpha_composite(sky.convert('RGBA'), clouds.filter(ImageFilter.GaussianBlur(6)))
water = Image.new('RGBA', sky.size)
c = ImageDraw.Draw(water)
for y in range(231, h):
    for x in range(w):
        t=(y-231)/89
        q=(sin(x*.022 + t*2) + sin(x*.045-y*.18)*.15 + 1.2)/2.4
        water.putpixel((x,y),(int(18+25*q),int(127+61*q-22*t),int(199+38*q-40*t),int(44+145*t)))
for y,a in [(248,70),(257,126),(269,104),(288,100),(312,146)]:
    c.line([(x,y+5*sin(x*.023+y*.12)+1.8*sin(x*.041)) for x in range(w)], fill=(188,252,255,a), width=1)
sky=Image.alpha_composite(sky,water)
decor = Image.new('RGBA',sky.size)
c = ImageDraw.Draw(decor)
for x, y, r in [(42,81,23),(77,166,11),(25,211,7),(90,39,6),(446,43,21),(480,126,33),(442,174,9),(494,238,17),(22,284,12),(78,292,18),(429,291,8),(155,28,12),(195,11,5),(354,25,20),(307,290,15),(369,306,9)]:
    c.ellipse((x-r,y-r,x+r,y+r),fill=(204,248,255,23),outline=(240,255,255,126),width=2)
    c.arc((x-r+2,y-r+2,x+r-2,y+r-2),205,293,fill=(255,255,255,229),width=2)
    c.ellipse((x-r*.59,y-r*.62,x-r*.3,y-r*.46),fill=(255,255,255,210))
for _ in range(52):
    x,y=rng.randrange(w),rng.randrange(h)
    if 95 < x < 415 and 65 < y < 272: continue
    r = rng.choice((1,1,2))
    c.ellipse((x-r,y-r,x+r,y+r), fill=(239,255,255,rng.randrange(35,128)))
# A curved vine and hand-shaped leaves sit at the edges, not under the page.
c.line([(5+i*.35,i*.62+5*sin(i*.06)) for i in range(137)], fill=(44,126,52,190), width=2)
c.line([(315+i*.86, 4+i*.5+5*sin(i*.031)) for i in range(115)], fill=(66,149,64,210), width=2)
for px,py,wid,length,flip in [(8,13,20,29,-1),(14,30,23,35,1),(19,50,14,25,-1),(32,65,16,24,1),(40,76,17,24,-1),(505,285,25,31,-1),(496,300,19,22,1),(331,13,14,22,-1),(344,24,26,17,1),(388,42,24,35,1),(408,53,17,26,-1)]:
    shape=[(px,py),(px+flip*wid*.73,py-length*.28),(px+flip*wid,py-length),(px+flip*wid*.37,py-length*.86),(px+flip*wid*.19,py-length*.55)]
    c.polygon(shape,fill=(87,184,61,204))
    c.line((px,py,px+flip*wid,py-length),fill=(198,235,135,210),width=1)
Image.alpha_composite(sky,decor).convert('RGB').save(out/'aero-lagoon.png',optimize=True)
aqua=Image.new('RGB',(512,320))
wood=Image.new('RGB',aqua.size)
for y in range(320):
    for x in range(512):
        a = 201 + (10 if y%6 in (0,1) else -4)
        aqua.putpixel((x,y),(a,a+4,a+8))
        fiber=sin(y*.62+sin(x*.022+y*.008)*1.9)*6+sin(y*.16+sin(x*.013)*3)*10+sin(y*.054+x*.019)*12
        wood.putpixel((x,y),(int(116+fiber*1.5),int(71+fiber),int(43+fiber*.75)))
aqua.save(out/'aqua-stripes.png',optimize=True)
wood.save(out/'wood-grain.png',optimize=True)

# Soft stipple on the original teal workstation backdrop. Unlike graph paper,
# the grain stays visually quiet behind the canvas.
irix = Image.new('RGB', (w,h))
grain = Random(1994)
for yy in range(h):
    for xx in range(w):
        speck = grain.randrange(-8,9)
        glow = int(11*exp(-3*((xx/w-.22)**2+(yy/h-.2)**2)))
        irix.putpixel((xx,yy), (56+speck+glow,117+speck+glow,107+speck+glow))
irix.save(out/'indigo-stipple.png',optimize=True)

# Tiny coastal town drawn at handset-screen resolution. No handset wallpaper,
# branded symbols or sprites from the visual reference are copied.
tw,th=192,120
town=Image.new('RGB',(tw,th),'#e4e2d2')
z=ImageDraw.Draw(town)
for yy in range(th):
    west=int(18+21*sin(yy*.042)-10*sin(yy*.071))
    east=west+34
    z.line((max(0,west),yy,east,yy),fill='#78b9c5')
    z.line((east,yy,east+3,yy),fill='#afc17a')
z.rectangle((51,0,89,29),fill='#bcd283')
z.rectangle((133,5,191,28),fill='#a9c98c')
z.rectangle((4,93,41,119),fill='#b5cb79')
z.rectangle((128,94,191,119),fill='#b3cb7f')
road='#c1b99b'
for yy in (15,44,73,104):
    z.rectangle((29,yy,191,yy+4),fill=road)
    for xx in range(33,191,8): z.line((xx,yy+2,xx+4,yy+2),fill='#f6efd9')
for xx in (67,114,151,177):
    z.rectangle((xx,4,xx+3,116),fill=road)
for yy in (15,73,104):
    west=int(18+21*sin(yy*.042)-10*sin(yy*.071))
    z.rectangle((max(west-3,0),yy,west+34,yy+4),fill='#bab296')
    for xx in range(max(west-2,0),west+34,4): z.point((xx,yy+2),fill='#eee7d2')
def house(x,y,roof):
    z.rectangle((x+1,y+4,x+8,y+10),fill='#eee4c7')
    z.polygon(((x,y+4),(x+4,y),(x+9,y+4),(x+9,y+5),(x,y+5)),fill=roof)
    z.rectangle((x+4,y+7,x+5,y+10),fill='#86795f')
    z.point((x+7,y+7),fill='#77aeba')
def tree(x,y):
    z.rectangle((x+2,y+4,x+2,y+7),fill='#877655')
    z.polygon(((x,y+1),(x+2,y),(x+4,y+1),(x+5,y+3),(x+3,y+5),(x+1,y+5),(x,y+3)),fill='#69975e')
    z.point((x+1,y+2),fill='#a1ba6b')
def tower(x,y,color,levels):
    z.rectangle((x,y,x+8,y+levels),fill=color)
    z.line((x+8,y,x+8,y+levels),fill='#a09981')
    for ry in range(y+2,y+levels,3):
        z.point((x+2,ry),fill='#e9e9d3')
        z.point((x+5,ry),fill='#edf4ec')
for x,y,c0 in [(74,2,'#d98470'),(95,23,'#789ba6'),(118,5,'#c98d71'),(160,4,'#b47e65'),
               (180,51,'#9d8ba8'),(157,83,'#c47968'),(62,91,'#86a4aa'),(117,106,'#bf8c75'),
               (71,108,'#ce866b'),(98,87,'#8a9e91'),(183,98,'#ce946d')]:
    house(x,y,c0)
for x,y,height in ((88,23,18),(121,20,19),(159,23,16),(108,52,19),(118,52,18),(184,25,16)):
    tower(x,y,'#aca88d',height)
for x,y in ((55,4),(59,24),(77,24),(140,4),(146,8),(185,5),(157,17),(11,92),(19,105),(27,110),
            (135,98),(144,105),(155,107),(169,99),(178,107),(86,84),(150,57),(183,66),(54,82)):
    tree(x,y)
for x,y in ((8,9),(30,34),(49,59),(25,84),(15,111),(2,58),(16,47)):
    z.line((x,y,x+4,y),fill='#b7d9d8')
    z.line((x+3,y-1,x+7,y-1),fill='#86bdc4')
z.polygon(((16,78),(26,78),(23,81),(18,81)),fill='#536b79')
z.polygon(((21,72),(21,77),(17,77)),fill='#fcf6d8')
z.rectangle((63,58,70,66),fill='#d1bd69')
z.line((66,50,66,65),fill='#a87967')
z.ellipse((64,48,68,52),fill='#e19c62')
town.resize((384,240), Image.Resampling.NEAREST).save(out/'technozen-town.png',optimize=True)

# Heisei personal-site stationery, drawn on a small grid and hard-scaled.
kawaii=Image.new('RGB',(128,80),'#F1DDFB')
k=ImageDraw.Draw(kawaii)
for y in range(0,80,8):
    for x in range(0,128,8):
        parity=(x//8%2,y//8%2)
        k.rectangle((x,y,x+7,y+7),fill=['#F7EBFC','#EBD1F1','#F8D5F0'][sum(parity)])
stitch='#A46DAD'
def heart(draw,x,y,color,outline):
    points=[(x,y+2),(x+2,y),(x+4,y),(x+6,y+2),(x+8,y),(x+10,y),(x+12,y+2),(x+12,y+5),(x+6,y+11),(x,y+5)]
    draw.polygon(points, fill=color, outline=outline)
for y in range(2,80,19):
    for x in range(4+(7 if y%2 else 0),128,23):
        heart(k,x,y,['#FF8ECB','#AEE3FD','#F9DF8B'][(x//23+y//19)%3],stitch)
        k.point((x+3,y+3),fill='#FFFFFF')
        k.line((x+16,y+12,x+20,y+12),fill='#FFFEFA')
        k.line((x+18,y+10,x+18,y+14),fill='#FFFEFA')
kawaii.resize((w,h), Image.Resampling.NEAREST).save(out/'heisei-stationery.png',optimize=True)

# Screenshot-inspired original strawberry wrapping paper, not a crop or copied sprite.
berry=Image.new('RGB',(128,80),'#F7BEAB')
b=ImageDraw.Draw(berry)
for y in range(80):
    for x in range(128):
        if x%2 == y%2 and (x+2*y)%6 < 2:
            b.point((x,y),fill='#FBD0B6')
for y in range(-4,80,19):
    for x in range(-3+(9 if y%2 else 0),128,22):
        heart(b,x,y,'#FEDCC1','#ECAA90')
        b.polygon([(x+4,y+3),(x+9,y+3),(x+9,y+6),(x+7,y+9),(x+5,y+9),(x+3,y+6)],
            fill='#EE8D77', outline='#BF7156')
        b.line((x+5,y+3,x+6,y+1,x+8,y+3),fill='#8FA654',width=1)
        for px,py in [(5,5),(7,6),(6,8),(8,4)]: b.point((x+px,y+py),fill='#FFF6B2')
        b.line((x+15,y+12,x+19,y+12),fill='#FBEAA4')
        b.line((x+17,y+10,x+17,y+14),fill='#FBEAA4')
berry.resize((w,h), Image.Resampling.NEAREST).save(out/'strawberry-pillow.png',optimize=True)

# Glossy pink heart wallpaper in the style of early desktop skins.
from PIL import ImageChops
pink = Image.new('RGB',(w,h))
for yy in range(h):
    for xx in range(w):
        shine=exp(-6*((xx/w-.24)**2+(yy/h-.14)**2))
        pink.putpixel((xx,yy),(250+int(4*shine),157+int(49*shine),197+int(30*shine)))
pink=pink.convert('RGBA')
for hx,hy,scale in [(57,41,30),(243,30,37),(417,48,41),(469,145,23),(29,182,25),
                    (441,267,38),(102,276,40),(283,290,28),(13,310,14),(369,210,26),(202,165,32)]:
    shape=Image.new('L',(w,h))
    q=ImageDraw.Draw(shape)
    q.ellipse((hx-scale,hy-scale*.57,hx+1,hy+scale*.42),fill=255)
    q.ellipse((hx-1,hy-scale*.57,hx+scale,hy+scale*.42),fill=255)
    q.polygon(((hx-scale,hy-scale*.1),(hx+scale,hy-scale*.1),(hx+scale*.7,hy+scale*.43),
               (hx,hy+scale*.91),(hx-scale*.7,hy+scale*.43)),fill=255)
    shadow=Image.new('RGBA',(w,h),'#963259')
    shadow.putalpha(ImageChops.offset(shape,1,4).filter(ImageFilter.GaussianBlur(4)).point(lambda v: v//3))
    pink=Image.alpha_composite(pink,shadow)
    glow=Image.new('RGBA',(w,h))
    q=ImageDraw.Draw(glow)
    for yy in range(max(0,int(hy-scale)), min(h,int(hy+scale+2))):
        t=(yy-hy)/scale
        pale=exp(-((t+.26)/.30)**2)
        q.line((int(hx-scale),yy,int(hx+scale),yy),
            fill=(244+int(11*pale),96+int(132*pale),147+int(91*pale),255), width=1)
    inner=shape.filter(ImageFilter.MinFilter(5))
    edge=Image.new('RGBA',(w,h),'#F9B6D2')
    edge.putalpha(shape)
    pink=Image.alpha_composite(pink,edge)
    glow.putalpha(inner)
    pink=Image.alpha_composite(pink,glow)
pink.convert('RGB').save(out/'heisei-gloss-hearts.png',optimize=True)

# Original ink on warm paper. The broad, tapered marks and imperfect registration
# recall monochrome flip-phone wallpapers; these are not taken from a handset graphic.
ink_rng = Random(2004)
ink = Image.new('RGB',(w,h))
for y in range(h):
    for x in range(w):
        wash = .47*exp(-((x-122)/125)**2-((y-145)/95)**2)+.57*exp(-((x-441)/76)**2-((y-254)/100)**2)
        noise = ink_rng.gauss(0, 1.9) + sin(x*.06+y*.042)*2
        v = int(195 + 32*wash + noise)
        ink.putpixel((x,y), (v+3,v,v-5))
wash = Image.new('RGBA',(w,h))
i = ImageDraw.Draw(wash)
def ink_curve(draw, points, color, width, phase=0):
    # Cubic brush spine with pressure taper and small edge irregularities.
    (ax,ay),(bx,by),(cx,cy),(dx,dy) = points
    sides = ([],[])
    for j in range(65):
        t = j/64
        q = 1-t
        x = q**3*ax+3*q*q*t*bx+3*q*t*t*cx+t**3*dx
        y = q**3*ay+3*q*q*t*by+3*q*t*t*cy+t**3*dy
        vx = 3*(q*q*(bx-ax)+2*q*t*(cx-bx)+t*t*(dx-cx))
        vy = 3*(q*q*(by-ay)+2*q*t*(cy-by)+t*t*(dy-cy))
        length=max(1,(vx*vx+vy*vy)**.5)
        r=.25+width*max(0,sin(t*3.14159265)**.78)*(.73+.2*sin(t*9+phase))
        sides[0].append((x-vy/length*r,y+vx/length*r))
        sides[1].append((x+vy/length*r*.81,y-vx/length*r*.81))
    draw.polygon(sides[0]+sides[1][::-1], fill=color)

for coords,width in [(((-26,233),(119,137),(-1,111),(121,-12)),27),
                     (((-6,177),(12,86),(106,90),(126,66)),13),
                     (((390,326),(503,240),(386,172),(486,105)),24)]:
    ink_curve(i,coords,(45,41,42,72),width*1.7,1)
ink=Image.alpha_composite(ink.convert('RGBA'),wash.filter(ImageFilter.GaussianBlur(5)))
line = Image.new('RGBA',(w,h))
i = ImageDraw.Draw(line)
ink_curve(i,((-34,245),(130,158),(-4,113),(119,-16)),(23,21,24,220),25,.6)
ink_curve(i,((-8,190),(16,113),(81,103),(132,62)),(27,24,26,194),8,2)
ink_curve(i,((371,328),(511,236),(387,190),(478,108)),(33,28,31,209),19,1)
ink_curve(i,((420,297),(468,281),(433,208),(488,200)),(115,34,40,212),9,4)
for x,y,side in [(51,239,1),(62,215,-1),(72,197,1),(80,177,-1),(425,82,1),(444,68,-1),(464,52,1),(477,35,-1)]:
    ink_curve(i,((x,y),(x+side*13,y-15),(x+side*33,y-16),(x+side*41,y-27)),(53,51,54,113),5)
for row in range(8):
    for col in range(7):
        if (row+col)%6 == 4: continue
        x,y=438+col*9,209+row*10
        i.ellipse((x,y,x+6,y+6),fill=(244,238,226,28),outline=(246,240,235,134),width=1)
for _ in range(112):
    x,y=ink_rng.randrange(w),ink_rng.randrange(h)
    if 115 < x < 390: continue
    r=ink_rng.choice([.6,.8,1.1,1.7,2.2])
    i.ellipse((x-r,y-r,x+r,y+r),fill=(29,25,28,ink_rng.randrange(20,92)))
Image.alpha_composite(ink,line).convert('RGB').quantize(96).save(out/'ink-rhythm.png',optimize=True)

# Original early visual-novel options-screen art: pale sky, corner light
# leaks, layered cloud banks, ornamental blue frame. No game sprites or logos.
summer = Image.new('RGB',(w,h))
for y in range(h):
    for x in range(w):
        t=y/h
        light=exp(-((x-122)/209)**2-((y-125)/165)**2)
        leak=exp(-((x-35)/39)**2-((y-26)/26)**2)
        lime=exp(-((x-125)/55)**2-((y-21)/25)**2)
        summer.putpixel((x,y),(
            min(255,int(124+77*t+56*light+58*leak+31*lime)),
            min(255,int(169+42*t+48*light+18*leak+37*lime)),
            min(255,int(231+13*t+17*light-17*leak-24*lime))))
summer=summer.convert('RGBA')
cloud_rng=Random(2002)
for coords,blur,tone in [([(491,60),(482,202),(11,255),(136,292),(359,317)],5,(216,235,255,172)),
                        ([(491,56),(486,198),(11,249),(136,287),(359,313)],3.2,(255,255,255,217))]:
    film=Image.new('RGBA',(w,h))
    f=ImageDraw.Draw(film)
    for x,y in coords:
        for j in range(13):
            dx,dy=cloud_rng.randint(-40,39),cloud_rng.randint(-7,7)
            a,b=cloud_rng.randint(12,35),cloud_rng.randint(5,14)
            f.ellipse((x+dx-a,y+dy-b,x+dx+a,y+dy+b), fill=tone)
    summer=Image.alpha_composite(summer,film.filter(ImageFilter.GaussianBlur(blur)))
ornament=Image.new('RGBA',(w,h))
f=ImageDraw.Draw(ornament)
f.rectangle((11,11,w-12,h-12),outline=(53,83,144,178),width=1)
f.rectangle((13,13,w-14,h-14),outline=(255,255,255,130),width=1)
for x,y,sign in [(14,306,1),(496,15,-1)]:
    arc=[(x+sign*(12-k*.06)*sin(k*.13), y+(12-k*.06)*sin(k*.13+1.5708)) for k in range(145)]
    f.line(arc, fill=(56,86,153,165),width=1)
for x,y in [(38,65),(72,37),(466,101),(454,264),(82,281)]:
    f.line((x-3,y,x+3,y),fill=(255,255,255,178),width=1)
    f.line((x,y-3,x,y+3),fill=(255,255,255,178),width=1)
Image.alpha_composite(summer,ornament).convert('RGB').save(out/'summer-save.png',optimize=True)
