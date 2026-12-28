// Reads a STEP file with Open CASCADE and writes its solids as triangles, for 3DFastCraft to import.
//
//   StepConverter <in.step> <out> [linear mm] [angle in degrees]
//
// A program of its own rather than a library in the app: the app's download stays small, a file that
// brings Open CASCADE down does not take the app with it, and Open CASCADE's license, the LGPL, wants
// its libraries to be replaceable, which they are as files beside this one.
//
// What it writes, all little-endian: "FCST", version 1, and the number of parts. Then for each part the
// length of its name and the name in UTF-8, the same for the assembly it is in, whether it has a color and
// that as three bytes, the points as three floats each in millimetres, and the triangles as three ints each.

// First: Open CASCADE takes it in as well, without the part that turns text into UTF-8.
#define NOMINMAX
#include <windows.h>

#include <BRepMesh_IncrementalMesh.hxx>
#include <BRep_Tool.hxx>
#include <BRepTools.hxx>
#include <IMeshTools_Parameters.hxx>
#include <Interface_Static.hxx>
#include <Message.hxx>
#include <Message_Messenger.hxx>
#include <Poly_Triangulation.hxx>
#include <Quantity_Color.hxx>
#include <STEPCAFControl_Reader.hxx>
#include <Standard_Failure.hxx>
#include <TCollection_AsciiString.hxx>
#include <TDataStd_Name.hxx>
#include <TDF_LabelSequence.hxx>
#include <TDocStd_Document.hxx>
#include <TopExp_Explorer.hxx>
#include <TopoDS.hxx>
#include <TopoDS_Face.hxx>
#include <XCAFApp_Application.hxx>
#include <XCAFDoc_ColorTool.hxx>
#include <XCAFDoc_DocumentTool.hxx>
#include <XCAFDoc_ShapeTool.hxx>

#include <cmath>
#include <cstdint>
#include <fstream>
#include <iostream>
#include <string>
#include <vector>

namespace
{
    struct Part
    {
        std::string name, assembly;
        bool coloured = false;
        uint8_t rgb[3] = {0, 0, 0};
        std::vector<float> points;
        std::vector<int32_t> triangles;
    };

    std::string utf8(const wchar_t* text)
    {
        int size = WideCharToMultiByte(CP_UTF8, 0, text, -1, nullptr, 0, nullptr, nullptr);
        std::string out(size > 0 ? size - 1 : 0, '\0');
        if (size > 1) WideCharToMultiByte(CP_UTF8, 0, text, -1, &out[0], size, nullptr, nullptr);
        return out;
    }

    std::string nameOf(const TDF_Label& label)
    {
        Handle(TDataStd_Name) name;
        if (!label.FindAttribute(TDataStd_Name::GetID(), name)) return "";
        std::string text = TCollection_AsciiString(name->Get()).ToCString();
        // What Open CASCADE calls a thing the file has no name for.
        if (text.compare(0, 2, "=>") == 0 || text == "SOLID" || text == "COMPOUND" || text == "SHELL") return "";
        // And what some programs call one: the file it was drawn in.
        for (const char* ending : {".STEP", ".step", ".STP", ".stp", ".SLDPRT", ".sldprt", ".ipt", ".prt"})
        {
            const std::string end = ending;
            if (text.size() > end.size() && text.compare(text.size() - end.size(), end.size(), end) == 0) return text.substr(0, text.size() - end.size());
        }
        return text;
    }

    bool colourOf(const Handle(XCAFDoc_ColorTool)& colours, const TDF_Label& label, Quantity_Color& colour)
    {
        return colours->GetColor(label, XCAFDoc_ColorSurf, colour) || colours->GetColor(label, XCAFDoc_ColorGen, colour);
    }

    // On the solid itself, or on the first of its faces that has one.
    bool colourOf(const Handle(XCAFDoc_ColorTool)& colours, const TopoDS_Shape& shape, Quantity_Color& colour)
    {
        if (colours->GetColor(shape, XCAFDoc_ColorSurf, colour) || colours->GetColor(shape, XCAFDoc_ColorGen, colour)) return true;
        for (TopExp_Explorer face(shape, TopAbs_FACE); face.More(); face.Next())
            if (colours->GetColor(face.Current(), XCAFDoc_ColorSurf, colour) || colours->GetColor(face.Current(), XCAFDoc_ColorGen, colour)) return true;
        return false;
    }

    void add(Part& part, const TopoDS_Shape& shape)
    {
        for (TopExp_Explorer at(shape, TopAbs_FACE); at.More(); at.Next())
        {
            const TopoDS_Face& face = TopoDS::Face(at.Current());
            TopLoc_Location place;
            Handle(Poly_Triangulation) mesh = BRep_Tool::Triangulation(face, place);
            if (mesh.IsNull()) continue;

            const gp_Trsf& move = place.Transformation();
            const auto base = static_cast<int32_t>(part.points.size() / 3);
            for (int i = 1; i <= mesh->NbNodes(); i++)
            {
                gp_Pnt p = mesh->Node(i).Transformed(move);
                part.points.push_back(static_cast<float>(p.X()));
                part.points.push_back(static_cast<float>(p.Y()));
                part.points.push_back(static_cast<float>(p.Z()));
            }

            // A face of the back of its surface is wound the other way, and a mirrored part once more.
            const bool turned = (face.Orientation() == TopAbs_REVERSED) != (move.IsNegative() == Standard_True);
            for (int i = 1; i <= mesh->NbTriangles(); i++)
            {
                int a, b, c;
                mesh->Triangle(i).Get(a, b, c);
                if (turned) std::swap(b, c);
                part.triangles.push_back(base + a - 1);
                part.triangles.push_back(base + b - 1);
                part.triangles.push_back(base + c - 1);
            }
        }
    }

    struct Reader
    {
        Handle(XCAFDoc_ShapeTool) shapes;
        Handle(XCAFDoc_ColorTool) colours;
        std::vector<Part> parts;

        void walk(const TDF_Label& label, const TopLoc_Location& above, const std::string& assembly, std::string called, bool coloured, Quantity_Color colour)
        {
            TDF_Label what = label;
            const TopLoc_Location here = above * shapes->GetLocation(label);
            Quantity_Color own;
            if (colourOf(colours, label, own)) { coloured = true; colour = own; }

            TDF_Label referred;
            if (shapes->GetReferredShape(label, referred))
            {
                // The product's own name says what it is; the place it is used at often only counts.
                const std::string product = nameOf(referred);
                if (!product.empty()) called = product;
                else if (called.empty()) called = nameOf(label);
                if (!coloured && colourOf(colours, referred, own)) { coloured = true; colour = own; }
                what = referred;
            }
            else if (called.empty()) called = nameOf(label);

            if (shapes->IsAssembly(what))
            {
                TDF_LabelSequence inside;
                shapes->GetComponents(what, inside);
                for (int i = 1; i <= inside.Length(); i++) walk(inside.Value(i), here, assembly.empty() ? called : assembly, "", coloured, colour);
                return;
            }

            // Where it is stands in the place alone: the shape of a label used directly has its own already.
            TopoDS_Shape shape = shapes->GetShape(what);
            if (shape.IsNull()) return;
            shape = what.IsEqual(label) ? shape.Located(above * shape.Location()) : shape.Located(here * shape.Location());
            solids(shape, shapes->GetShape(what), assembly, called, coloured, colour);
        }

        void solids(const TopoDS_Shape& placed, const TopoDS_Shape& original, const std::string& assembly, const std::string& called, bool coloured, const Quantity_Color& colour)
        {
            // The colors are kept by the shape before it was put in its place.
            TopExp_Explorer at(placed, TopAbs_SOLID), first(original, TopAbs_SOLID);
            int count = 0;
            for (; at.More(); at.Next(), first.Next(), count++) one(at.Current(), first.Current(), assembly, called, coloured, colour);
            if (count > 0) return;
            for (TopExp_Explorer shell(placed, TopAbs_SHELL), was(original, TopAbs_SHELL); shell.More(); shell.Next(), was.Next(), count++)
                one(shell.Current(), was.Current(), assembly, called, coloured, colour);
            if (count == 0) one(placed, original, assembly, called, coloured, colour);
        }

        void one(const TopoDS_Shape& placed, const TopoDS_Shape& original, const std::string& assembly, const std::string& called, bool coloured, Quantity_Color colour)
        {
            Part part;
            part.name = called;
            part.assembly = assembly;
            Quantity_Color own;
            if (colourOf(colours, original, own)) { coloured = true; colour = own; }
            if (coloured)
            {
                double r, g, b;
                colour.Values(r, g, b, Quantity_TOC_sRGB);
                part.coloured = true;
                part.rgb[0] = static_cast<uint8_t>(std::lround(r * 255));
                part.rgb[1] = static_cast<uint8_t>(std::lround(g * 255));
                part.rgb[2] = static_cast<uint8_t>(std::lround(b * 255));
            }
            add(part, placed);
            if (!part.triangles.empty()) parts.push_back(std::move(part));
        }
    };

    void write(std::ofstream& to, const std::string& text)
    {
        const auto length = static_cast<int32_t>(text.size());
        to.write(reinterpret_cast<const char*>(&length), 4);
        to.write(text.data(), length);
    }

    int run(int count, wchar_t** given)
    {
        if (count < 3)
        {
            std::cerr << "StepConverter <in.step> <out> [linear mm] [angle in degrees]\n";
            return 2;
        }
        const double linear = count > 3 ? _wtof(given[3]) : 0.05, angle = (count > 4 ? _wtof(given[4]) : 12.0) * 3.14159265358979 / 180.0;

        // It talks on the output by itself; only what is said here is meant to be read.
        Message::DefaultMessenger()->ChangePrinters().Clear();

        Handle(TDocStd_Document) document;
        XCAFApp_Application::GetApplication()->NewDocument("MDTV-XCAF", document);
        STEPCAFControl_Reader step;
        step.SetColorMode(Standard_True);
        step.SetNameMode(Standard_True);
        step.SetLayerMode(Standard_False);
        Interface_Static::SetCVal("xstep.cascade.unit", "MM");

        if (step.ReadFile(utf8(given[1]).c_str()) != IFSelect_RetDone) { std::cerr << "unreadable\n"; return 3; }
        std::cout << "read" << std::endl;
        if (!step.Transfer(document)) { std::cerr << "unreadable\n"; return 3; }
        std::cout << "built" << std::endl;

        Reader reader;
        reader.shapes = XCAFDoc_DocumentTool::ShapeTool(document->Main());
        reader.colours = XCAFDoc_DocumentTool::ColorTool(document->Main());

        TDF_LabelSequence roots;
        reader.shapes->GetFreeShapes(roots);
        // Once for each shape however often it is used, and all of a file at once: faces that share an edge share its points.
        for (int i = 1; i <= roots.Length(); i++)
        {
            IMeshTools_Parameters fine;
            fine.Deflection = linear;
            fine.Angle = angle;
            fine.InParallel = Standard_True;
            // No facet smaller than that: a screw's thread came as a quarter of a million triangles.
            fine.MinSize = linear * 2;
            BRepMesh_IncrementalMesh(reader.shapes->GetShape(roots.Value(i)), fine);
        }
        std::cout << "meshed" << std::endl;
        for (int i = 1; i <= roots.Length(); i++) reader.walk(roots.Value(i), TopLoc_Location(), "", "", false, Quantity_Color());
        if (reader.parts.empty()) { std::cerr << "empty\n"; return 4; }

        std::ofstream to(given[2], std::ios::binary);
        const int32_t version = 1, parts = static_cast<int32_t>(reader.parts.size());
        to.write("FCST", 4);
        to.write(reinterpret_cast<const char*>(&version), 4);
        to.write(reinterpret_cast<const char*>(&parts), 4);
        for (const Part& part : reader.parts)
        {
            write(to, part.name);
            write(to, part.assembly);
            const char coloured = part.coloured ? 1 : 0;
            to.write(&coloured, 1);
            to.write(reinterpret_cast<const char*>(part.rgb), 3);
            const auto points = static_cast<int32_t>(part.points.size() / 3), triangles = static_cast<int32_t>(part.triangles.size() / 3);
            to.write(reinterpret_cast<const char*>(&points), 4);
            to.write(reinterpret_cast<const char*>(part.points.data()), part.points.size() * sizeof(float));
            to.write(reinterpret_cast<const char*>(&triangles), 4);
            to.write(reinterpret_cast<const char*>(part.triangles.data()), part.triangles.size() * sizeof(int32_t));
        }
        to.close();
        if (!to) { std::cerr << "unwritable\n"; return 5; }
        return 0;
    }
}

int wmain(int count, wchar_t** given)
{
    // No box from Windows when it goes down: the app is told by the exit code.
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);
    try { return run(count, given); }
    catch (const Standard_Failure& failed) { std::cerr << "failed: " << failed.GetMessageString() << "\n"; }
    catch (const std::exception& failed) { std::cerr << "failed: " << failed.what() << "\n"; }
    catch (...) { std::cerr << "failed\n"; }
    return 1;
}
