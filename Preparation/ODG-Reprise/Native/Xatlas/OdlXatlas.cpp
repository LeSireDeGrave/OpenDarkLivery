// SPDX-License-Identifier: GPL-3.0-or-later
#include "xatlas.h"
#include <algorithm>
#include <memory>

extern "C" __declspec(dllexport) int OdlGenerateAtlas(
    const float* positions, unsigned vertexCount, const unsigned* indices, unsigned indexCount,
    const unsigned* panels, unsigned resolution, float* uv, int* charts, float* extent)
{
    try {
        std::unique_ptr<xatlas::Atlas, decltype(&xatlas::Destroy)> atlas(xatlas::Create(), xatlas::Destroy);
        xatlas::MeshDecl mesh;
        mesh.vertexPositionData = positions;
        mesh.vertexPositionStride = 3 * sizeof(float);
        mesh.vertexCount = vertexCount;
        mesh.indexData = indices;
        mesh.indexCount = indexCount;
        mesh.indexFormat = xatlas::IndexFormat::UInt32;
        mesh.faceMaterialData = panels;
        if (xatlas::AddMesh(atlas.get(), mesh) != xatlas::AddMeshError::Success)
            return 1;
        xatlas::ChartOptions chart;
        chart.fixWinding = true;
        chart.maxIterations = 4;
        chart.maxCost = 2.8f;
        xatlas::PackOptions pack;
        pack.resolution = resolution;
        pack.padding = 3;
        pack.rotateCharts = true;
        xatlas::Generate(atlas.get(), chart, pack);
        if (atlas->meshCount != 1 || atlas->atlasCount != 1 || atlas->meshes[0].indexCount != indexCount)
            return 2;
        const auto& output = atlas->meshes[0];
        extent[0] = static_cast<float>(std::max(resolution, std::max(atlas->width, atlas->height)));
        extent[1] = static_cast<float>(atlas->width);
        extent[2] = static_cast<float>(atlas->height);
        for (unsigned i = 0; i < indexCount; ++i) {
            const auto& vertex = output.vertexArray[output.indexArray[i]];
            if (vertex.xref != indices[i])
                return 3;
            uv[2 * i] = vertex.uv[0];
            uv[2 * i + 1] = vertex.uv[1];
            charts[i] = vertex.chartIndex;
        }
        return 0;
    } catch (...) {
        return 4;
    }
}
