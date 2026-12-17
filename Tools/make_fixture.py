#!/usr/bin/env python3
"""Create an original synthetic, canonical T-pose VRMA; no model or GPU required."""
import json, math, struct, pathlib
ROOT=pathlib.Path(__file__).resolve().parents[1]
def create():
    names=['hips','spine','chest','upperChest','neck','head']
    nodes=[]; bones={}; parents={}
    def add(n,p,pos):
        i=len(nodes);bones[n]={'node':i};nodes.append({'name':n,'translation':pos})
        if p is not None:nodes[bones[p]['node']].setdefault('children',[]).append(i)
    add('hips',None,[0,.9,0]);p='hips'
    for n in names[1:]:add(n,p,[0,.1,0]);p=n
    for s,x in [('left',1),('right',-1)]:
        p='upperChest'
        for suffix,pos in [('Shoulder',[.10*x,.08,0]),('UpperArm',[.12*x,0,0]),('LowerArm',[.27*x,0,0]),('Hand',[.24*x,0,0])]:n=s+suffix;add(n,p,pos);p=n
        p='hips'
        for suffix,pos in [('UpperLeg',[.09*x,-.06,0]),('LowerLeg',[0,-.42,0]),('Foot',[0,-.42,0])]:n=s+suffix;add(n,p,pos);p=n
    data=bytearray();views=[];access=[];samplers=[];channels=[]
    def accessor(vals,width):
        b=struct.pack('<'+'f'*len(vals),*vals);views.append({'buffer':0,'byteOffset':len(data),'byteLength':len(b)});data.extend(b)
        a={'bufferView':len(views)-1,'componentType':5126,'count':len(vals)//width,'type':{1:'SCALAR',3:'VEC3',4:'VEC4'}[width]}
        if width==1:a.update(min=[min(vals)],max=[max(vals)])
        access.append(a);return len(access)-1
    times=[0,.5,1,1.5,2];ta=accessor(times,1)
    def channel(n,path,values,width):
        a=accessor([x for row in values for x in row],width);samplers.append({'input':ta,'output':a,'interpolation':'LINEAR'});channels.append({'sampler':len(samplers)-1,'target':{'node':bones[n]['node'],'path':path}})
    def q(deg):return [0,0,math.sin(math.radians(deg)/2),math.cos(math.radians(deg)/2)]
    for n in bones:
        angles=([-70,-70,-70,-70,-70] if n=='leftUpperArm' else [70,-35,70,-35,70] if n=='rightUpperArm' else [0]*5)
        channel(n,'rotation',[q(a) for a in angles],4)
    channel('hips','translation',[[0,.9,0]]*5,3)
    g={'asset':{'version':'2.0','generator':'MotionAI synthetic fixture'},'extensionsUsed':['VRMC_vrm_animation'],'extensions':{'VRMC_vrm_animation':{'specVersion':'1.0','humanoid':{'humanBones':bones}}},'scene':0,'scenes':[{'nodes':[0]}],'nodes':nodes,'buffers':[{'byteLength':len(data)}],'bufferViews':views,'accessors':access,'animations':[{'samplers':samplers,'channels':channels}]}
    j=json.dumps(g,separators=(',',':')).encode();j+=b' '*((-len(j))%4)
    return struct.pack('<III',0x46546c67,2,28+len(j)+len(data))+struct.pack('<II',len(j),0x4e4f534a)+j+struct.pack('<II',len(data),0x004e4942)+data
if __name__=='__main__':
    p=ROOT/'Samples~'/'QuickStart'/'test-wave.vrma';p.write_bytes(create());print(p)
