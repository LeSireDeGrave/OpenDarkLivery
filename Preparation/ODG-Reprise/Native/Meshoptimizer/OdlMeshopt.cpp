// SPDX-License-Identifier: GPL-3.0-or-later
#include "meshoptimizer.h"

extern "C" __declspec(dllexport) int OdlDecodeMeshopt(unsigned char* output, unsigned count,
    unsigned stride, const unsigned char* input, unsigned length, int mode, int filter)
{
    int status;
    switch (mode) {
    case 0: status = meshopt_decodeVertexBuffer(output, count, stride, input, length); break;
    case 1: status = meshopt_decodeIndexBuffer(output, count, stride, input, length); break;
    case 2: status = meshopt_decodeIndexSequence(output, count, stride, input, length); break;
    default: return -1;
    }
    if (status != 0) return status;
    switch (filter) {
    case 0: break;
    case 1: meshopt_decodeFilterOct(output, count, stride); break;
    case 2: meshopt_decodeFilterQuat(output, count, stride); break;
    case 3: meshopt_decodeFilterExp(output, count, stride); break;
    default: return -1;
    }
    return 0;
}
