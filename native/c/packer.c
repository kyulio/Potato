#include "potato.h"
#include <math.h>

struct packer
{
    int width, height, wide, high, mode, stride, top;
    byte *blocks, *memory, *band, *tail;
    // Only for resizing. The next row of the result, and for every column the pixels to mix and the weight of the second.
    packer *result;
    int *columns, next;
};

static bool fits(int width, int height, int wide, int high, int mode)
{
    return (wide | high) % 4 == 0 && wide > 0 && high > 0 && (mode == RESIZE ? abs(wide - width) <= 2 && abs(high - height) <= 2 :
        wide >= width && high >= height && wide - width <= 8 && high - height <= 8);
}

// As in BlockCodec.Resize: the two pixels of the image nearest to one of the result, and the weight of the second of 256.
static void mix(int i, int from, int to, int *found)
{
    double place = (i + .5) * ((double)from / to) - .5;
    int first = (int)floor(place);
    found[0] = first < 0 ? 0 : min(first, from - 1);
    found[1] = first < 0 ? 0 : min(first + 1, from - 1);
    found[2] = first < 0 || first >= from - 1 ? 0 : (int)nearbyint((place - first) * 256.);
}

packer *packer_new(int width, int height, int wide, int high, int mode, byte *blocks)
{
    packer *p = fits(width, height, wide, high, mode) ? calloc(1, sizeof *p) : NULL;
    if (!p) return NULL;
    *p = (packer){ .width = width, .height = height, .wide = wide, .high = high, .mode = mode, .blocks = blocks };
    if (mode != RESIZE)
    {
        p->stride = wide * 4;
        // The blocks with added rows come last, because these may be copies of the last row to arrive.
        p->top = high == height ? height : height & ~3;
        p->band = p->memory = malloc((size_t)(4 + high - p->top) * p->stride + 64);
        p->tail = p->memory + 4 * (ptrdiff_t)p->stride;
    }
    else
    {
        p->stride = width * 4 + 64;
        p->memory = malloc(2 * (size_t)p->stride + (size_t)wide * 12);
        p->columns = (int *)(p->memory + 2 * (ptrdiff_t)p->stride);
        p->result = packer_new(wide, high, wide, high, EDGE, blocks);
        p->next = high - 1;
    }
    if (!p->memory || mode == RESIZE && !p->result)
    {
        packer_free(p);
        return NULL;
    }
    for (int x = 0; mode == RESIZE && x < wide; x++) mix(x, width, wide, p->columns + x * 3);
    return p;
}

void packer_free(packer *p)
{
    if (!p) return;
    packer_free(p->result);
    free(p->memory);
    free(p);
}

byte *packer_place(packer *p, int y)
{
    return p->mode == RESIZE ? p->memory + (ptrdiff_t)(y & 1) * p->stride : y >= p->top ? p->tail + (ptrdiff_t)(y - p->top) * p->stride : p->band + (ptrdiff_t)(y & 3) * p->stride;
}

// As in PaddedImages.Spread.
static int source(const packer *p, int i, int side, int full) { return p->mode == EDGE || i >= (side + full + 1) / 2 ? side - 1 : 0; }

// Colors weigh as much as they are opaque, unless nothing is.
static uint32_t clear(const uint32_t *c, const int *w)
{
    int64_t a[4], sum = 0;
    for (int i = 0; i < 4; i++) sum += a[i] = (c[i] >> 24) * (int64_t)w[i];
    uint32_t alpha = (uint32_t)((sum + 32768) >> 16), color = alpha << 24;
    for (int shift = 0; shift < 24; shift += 8)
    {
        int64_t plain = 32768, weighed = sum >> 1;
        for (int i = 0; i < 4; i++)
        {
            plain += (int64_t)(c[i] >> shift & 255) * w[i];
            weighed += (int64_t)(c[i] >> shift & 255) * a[i];
        }
        color |= (uint32_t)(byte)(alpha == 0 ? plain >> 16 : weighed / sum) << shift;
    }
    return color;
}

INLINE i32x4 channels(uint32_t color)
{
    u8x16 v = (u8x16)(u32x4){ color }, none = { 0 };
    return (i32x4)shuffle(v, none, 0, 16, 16, 16, 1, 16, 16, 16, 2, 16, 16, 16, 3, 16, 16, 16);
}

static void mixed(const packer *p, const uint32_t *a, const uint32_t *b, int down, uint32_t *to)
{
    int up = 256 - down;
    for (int x = 0; x < p->wide; x++)
    {
        const int *at = p->columns + x * 3;
        int across = at[2], back = 256 - across;
        uint32_t c[4] = { a[at[0]], a[at[1]], b[at[0]], b[at[1]] };
        if (c[0] == c[1] && c[0] == c[2] && c[0] == c[3]) to[x] = c[0];
        else if ((c[0] & c[1] & c[2] & c[3]) >> 24 != 255) to[x] = clear(c, (int[]){ back * up, across * up, back * down, across * down });
        else
        {
            i32x4 sum = ((channels(c[0]) * back + channels(c[1]) * across) * up + (channels(c[2]) * back + channels(c[3]) * across) * down + 32768) >> 16;
            to[x] = (uint32_t)(sum[0] | sum[1] << 8 | sum[2] << 16) | 0xff000000;
        }
    }
}

void packer_done(packer *p, int y)
{
    if (p->mode == RESIZE)
    {
        for (; p->next >= 0; p->next--)
        {
            int at[3];
            mix(p->next, p->height, p->high, at);
            if (at[0] != y) return;
            mixed(p, (uint32_t *)packer_place(p, at[0]), (uint32_t *)packer_place(p, at[1]), at[2], (uint32_t *)packer_place(p->result, p->next));
            packer_done(p->result, p->next);
        }
        return;
    }
    uint32_t *row = (uint32_t *)packer_place(p, y);
    for (int x = p->width; x < p->wide; x++) row[x] = row[source(p, x, p->width, p->wide)];
    if (y < p->top && (y & 3) == 0) blocks_row(p->band, p->stride, p->wide, p->blocks + (ptrdiff_t)(y >> 2) * p->stride);
    if (y != 0) return;
    for (int more = p->height; more < p->high; more++) memcpy(packer_place(p, more), packer_place(p, source(p, more, p->height, p->high)), p->stride);
    for (int more = p->top; more < p->high; more += 4) blocks_row(packer_place(p, more), p->stride, p->wide, p->blocks + (ptrdiff_t)(more >> 2) * p->stride);
}
