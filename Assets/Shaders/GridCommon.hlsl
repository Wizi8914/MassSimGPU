#ifndef GRID_COMMON_INCLUDED
#define GRID_COMMON_INCLUDED

float _HalfArena;
float _CellSize;
int _GridSize;

uint GetCellIndex(float3 pos)
{
    int2 cell = (int2)floor((pos.xz + _HalfArena) / _CellSize);
    cell = clamp(cell, 0, _GridSize - 1);
    return cell.x + cell.y * _GridSize;
}

#endif