/* Same scalar FP64 arithmetic in the OpenMP and OpenCL implementations.
   Affine rows: origin (2), inverse basis (4), origin and edges in world (9). */
#ifdef __OPENCL_VERSION__
#pragma OPENCL EXTENSION cl_khr_fp64 : enable
#pragma OPENCL FP_CONTRACT OFF
#define PTR __global
#define FN static inline
#else
#define PTR
#define FN static inline
#endif

FN int cell(double v, int n) {
    int i=(int)floor(v*n);
    return i<0?0:(i>=n?n-1:i);
}

FN int weights(PTR const double *t,double x,double y,double tol,double *v,double *w) {
    x-=t[0]; y-=t[1];
    *v=x*t[2]+y*t[3]; *w=x*t[4]+y*t[5];
    return *v>=-tol && *w>=-tol && 1-*v-*w>=-tol;
}

FN int visible_owner(int pixel,int width,int height,int grid,
        PTR const int *uo,PTR const int *ui,PTR const int *zo,PTR const int *zi,
        PTR const double *uv,PTR const double *xy,PTR const int *flags,
        PTR const unsigned char *mask,PTR const double *bounds) {
    if(mask[pixel]) return -1;
    double u=((pixel%width)+.5)/width, v=((pixel/width)+.5)/height;
    int tile=cell(u,grid)+grid*cell(v,grid), winner=-1;
    for(int k=uo[tile];k<uo[tile+1];k++) {
        int f=ui[k];
        PTR const double *t=uv+15*f;
        double a,b;
        if(!weights(t,u,v,1e-12,&a,&b)) continue;
        if(flags[f]<0) return -1;
        if(flags[f]==0) continue;
        double x=t[6]+a*t[9]+b*t[12], y=t[7]+a*t[10]+b*t[13], z=t[8]+a*t[11]+b*t[14];
        int box=cell((x-bounds[0])*bounds[2],grid)+grid*cell((y-bounds[1])*bounds[3],grid);
        int hidden=0;
        for(int j=zo[box];j<zo[box+1];j++) {
            int g=zi[j]; PTR const double *o=xy+9*g;
            if(g==f || o[6]+1e-8<z) continue;
            double m,n;
            if(weights(o,x,y,1e-9,&m,&n)) {
                /* depth at vertex 0 = maxZ - max(0, dz1, dz2) */
                double depth=o[6]-fmax(0.,fmax(o[7],o[8]))+m*o[7]+n*o[8];
                if(depth>z+1e-8) {hidden=1;break;}
            }
        }
        if(!hidden) winner=f;
    }
    return winner;
}

FN int sample_pattern(int motif,double x,double y) {
    if(motif==0 && fabs(y-.5)>=.055) return -1;
    if(motif==1 && fabs(y-.5-.17*sin(7*x))>=.055) return -1;
    if(motif==2 && fabs(y-.5)>=.26) return -1;
    if(motif==4 && fabs(fabs(x-.5)+y-.8)>=.06 && fabs(fabs(x-.5)+y-.59)>=.06) return -1;
    return motif==3 ? (((int)floor(x*8)+(int)floor(y*8))&1)*2 : ((int)floor((x+.45*y)*9)&3);
}

FN unsigned int paint(int pixel,int f,int width,int height,int motif,int aa,
        PTR const double *uv,PTR const double *transform,unsigned int base) {
    if(f<0) return base;
    const unsigned int palette[4]={0xff2aaef7u,0xffa95213u,0xff4231e1u,0xffd3edf2u};
    PTR const double *t=uv+15*f;
    unsigned int red=0,green=0,blue=0;
    for(int j=0;j<aa;j++) for(int i=0;i<aa;i++) {
        double u=((pixel%width)+(i+.5)/aa)/width,v=((pixel/width)+(j+.5)/aa)/height;
        double a,b; weights(t,u,v,0.,&a,&b);
        double x=t[6]+a*t[9]+b*t[12],y=t[7]+a*t[10]+b*t[13];
        int c=sample_pattern(motif,x*transform[0]+y*transform[1]+transform[2],
                                  x*transform[3]+y*transform[4]+transform[5]);
        unsigned int rgb=c<0?base:palette[c];
        red+=rgb&255;green+=(rgb>>8)&255;blue+=(rgb>>16)&255;
    }
    int n=aa*aa;
    return (base&0xff000000u) | ((red+n/2)/n) | (((green+n/2)/n)<<8) | (((blue+n/2)/n)<<16);
}

#ifdef __OPENCL_VERSION__
__kernel void prepare(int width,int height,int grid,PTR const int *uo,PTR const int *ui,
    PTR const int *zo,PTR const int *zi,PTR const double *uv,PTR const double *xy,
    PTR const int *flags,PTR const unsigned char *mask,PTR const double *bounds,PTR int *owners) {
    int p=get_global_id(0);
    owners[p]=visible_owner(p,width,height,grid,uo,ui,zo,zi,uv,xy,flags,mask,bounds);
}
__kernel void render(int width,int height,int motif,int aa,PTR const int *owners,
    PTR const double *uv,PTR const double *transform,PTR const unsigned int *base,
    PTR unsigned int *output,PTR const int *tiles) {
    int i=get_global_id(0),tile=tiles[i/256],cols=(width+15)/16;
    int x=(tile%cols)*16+i%16,y=(tile/cols)*16+(i/16)%16;
    if(x<width && y<height) {
        int p=y*width+x;
        if(owners[p]>=0)
            output[p]=paint(p,owners[p],width,height,motif,aa,uv,transform,base[p]);
    }
}
#endif

