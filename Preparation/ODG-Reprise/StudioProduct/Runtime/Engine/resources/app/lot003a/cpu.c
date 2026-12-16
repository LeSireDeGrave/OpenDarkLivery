#include <math.h>
#include <omp.h>
#include <png.h>
#include "projection.cl"

#define API __declspec(dllexport)

API void prepare(int width,int height,int grid,const int *uo,const int *ui,const int *zo,
        const int *zi,const double *uv,const double *xy,const int *flags,const unsigned char *mask,
        const double *bounds,int *owners,int threads) {
    #pragma omp parallel for schedule(dynamic,2048) num_threads(threads)
    for(int p=0;p<width*height;p++)
        owners[p]=visible_owner(p,width,height,grid,uo,ui,zo,zi,uv,xy,flags,mask,bounds);
}

API void render(int width,int height,int motif,int aa,const int *owners,const double *uv,
        const double *transform,const unsigned int *base,unsigned int *output,
        const int *tiles,int count,int threads) {
    int cols=(width+15)/16;
    #pragma omp parallel for schedule(static) num_threads(threads)
    for(int i=0;i<count;i++) {
        int x0=tiles[i]%cols*16,y0=tiles[i]/cols*16;
        for(int y=y0;y<y0+16 && y<height;y++) for(int x=x0;x<x0+16 && x<width;x++) {
            int p=y*width+x;
            if(owners[p]>=0)
                output[p]=paint(p,owners[p],width,height,motif,aa,uv,transform,base[p]);
        }
    }
}

/* PNG uses top-down scanlines; the API exposes bottom-up atlas coordinates. */
API int write_rgba(const char *path,int width,int height,const unsigned char *data) {
    png_image im={0}; im.version=PNG_IMAGE_VERSION; im.width=width; im.height=height; im.format=PNG_FORMAT_RGBA;
    int ok=png_image_write_to_file(&im,path,0,data,-4*width,NULL); png_image_free(&im); return ok;
}
API int read_rgba(const char *path,int width,int height,unsigned char *data) {
    png_image im={0}; im.version=PNG_IMAGE_VERSION;
    if(!png_image_begin_read_from_file(&im,path)) return 0;
    im.format=PNG_FORMAT_RGBA;
    int ok=im.width==(unsigned)width && im.height==(unsigned)height &&
           png_image_finish_read(&im,NULL,data,-4*width,NULL);
    png_image_free(&im); return ok;
}

