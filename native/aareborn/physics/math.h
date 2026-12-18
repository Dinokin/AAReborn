#pragma once
#include <cmath>

namespace aa::motion_math
{
    struct vector
    {
        float x, y, z;

        vector operator+(vector other) const { return {x + other.x, y + other.y, z + other.z}; }

        vector operator-(vector other) const { return {x - other.x, y - other.y, z - other.z}; }

        vector operator*(float scalar) const { return {x * scalar, y * scalar, z * scalar}; }

        vector operator/(float scalar) const { return {x / scalar, y / scalar, z / scalar}; }

        float dot(vector other) const { return x * other.x + y * other.y + z * other.z; }

        float length() const { return std::sqrt(dot(*this)); }

        vector normalized() const
        {
            float magnitude = length();
            return magnitude == 0 ? vector {} : *this / magnitude;
        }

        vector cross(vector other) const { return {y * other.z - z * other.y, z * other.x - x * other.z, x * other.y - y * other.x}; }
    };

    struct basis
    {
        vector x, y, z;

        basis transposed() const { return {{x.x, y.x, z.x}, {x.y, y.y, z.y}, {x.z, y.z, z.z}}; }

        vector operator*(vector point) const { return {x.dot(point), y.dot(point), z.dot(point)}; }

        basis operator*(basis other) const
        {
            auto columns = other.transposed();
            return basis {*this * columns.x, *this * columns.y, *this * columns.z}.transposed();
        }

        static basis pitch(float radians)
        {
            float s = std::sin(radians), c = std::cos(radians);
            return {{1, 0, 0}, {0, c, -s}, {0, s, c}};
        }

        static basis yaw(float radians)
        {
            float s = std::sin(radians), c = std::cos(radians);
            return {{c, 0, s}, {0, 1, 0}, {-s, 0, c}};
        }

        static basis roll(float radians)
        {
            float s = std::sin(radians), c = std::cos(radians);
            return {{c, -s, 0}, {s, c, 0}, {0, 0, 1}};
        }
    };

    struct joint
    {
        motion_math::basis basis;
        vector origin;
    };
}
